namespace IconifyBundle.Raster;

/// <summary>
/// Writes PNGs, losslessly, in the smallest of a few encodings of the same pixels: 8-bit RGBA, grey with
/// alpha when every pixel is grey, and a palette with transparency when there are at most 256 colours (an
/// icon in one colour has at most 256, one per alpha level). Each is tried unfiltered, with each of the
/// four row filters on every row, and with a filter picked per row (a large raster is tried unfiltered
/// only). The deflate stream is produced here (<see cref="Zlib"/>) rather than by
/// <c>System.IO.Compression</c>, whose output differs between zlib versions and runtimes: the same icon must
/// give the same bytes in the generator on .NET Framework (Visual Studio), on .NET (the CLI), and in the
/// build task, so builds stay deterministic and snapshots stay stable. Every choice here depends only on the
/// pixels, and ties go to the encoding tried first.
/// </summary>
static class PngEncoder
{
    static readonly byte[] signature = [137, 80, 78, 71, 13, 10, 26, 10];

    // Above this many raw bytes an encoding is tried unfiltered only, so a large raster (up to 1024 pixels
    // square) stays quick to encode. Icon sizes are far below it. Unfiltered is what usually wins for an
    // icon: flat colour and empty space, which LZ77 matches better raw than as differences.
    const int filterLimit = 64 * 1024;

    sealed class Layout(byte colourType, int bytesPerPixel, byte[] pixels, byte[]? palette, byte[]? transparency)
    {
        public byte ColourType { get; } = colourType;
        public int BytesPerPixel { get; } = bytesPerPixel;
        public byte[] Pixels { get; } = pixels;
        public byte[]? Palette { get; } = palette;
        public byte[]? Transparency { get; } = transparency;
    }

    public static byte[] Encode(byte[] rgba, int width, int height)
    {
        byte[]? best = null;
        foreach (var layout in Layouts(rgba, width, height))
        {
            var stride = width * layout.BytesPerPixel;
            var types = stride * height > filterLimit ? new[] { 0 } : new[] { 0, -1, 1, 2, 3, 4 };
            foreach (var type in types)
            {
                var filtered = Filter(layout.Pixels, stride, height, layout.BytesPerPixel, type);
                var png = Assemble(width, height, layout, Zlib.Compress(filtered));
                if (best is null ||
                    png.Length < best.Length)
                {
                    best = png;
                }
            }
        }

        return best!;
    }

    // RGBA first, as the most widely read, so it wins a tie.
    static IEnumerable<Layout> Layouts(byte[] rgba, int width, int height)
    {
        yield return new(6, 4, rgba, null, null);

        var count = width * height;
        var grey = true;
        var colours = new HashSet<uint>();
        for (var i = 0; i < count; i++)
        {
            var offset = i * 4;
            if (rgba[offset] != rgba[offset + 1] ||
                rgba[offset] != rgba[offset + 2])
            {
                grey = false;
            }

            if (colours.Count <= 256)
            {
                colours.Add(Key(rgba, offset));
            }
        }

        if (grey)
        {
            var pixels = new byte[count * 2];
            for (var i = 0; i < count; i++)
            {
                pixels[i * 2] = rgba[i * 4];
                pixels[i * 2 + 1] = rgba[i * 4 + 3];
            }

            yield return new(4, 2, pixels, null, null);
        }

        if (colours.Count <= 256)
        {
            // Ordered by alpha, so the opaque entries come last and tRNS can stop before them, and so the
            // indices of neighbouring edge pixels, which differ mostly in alpha, are close.
            var ordered = colours.OrderBy(_ => _).ToList();
            var index = new Dictionary<uint, byte>();
            var palette = new byte[ordered.Count * 3];
            var translucent = 0;
            for (var i = 0; i < ordered.Count; i++)
            {
                var key = ordered[i];
                index[key] = (byte)i;
                palette[i * 3] = (byte)(key >> 16);
                palette[i * 3 + 1] = (byte)(key >> 8);
                palette[i * 3 + 2] = (byte)key;
                if (key >> 24 != 255)
                {
                    translucent = i + 1;
                }
            }

            var transparency = new byte[translucent];
            for (var i = 0; i < translucent; i++)
            {
                transparency[i] = (byte)(ordered[i] >> 24);
            }

            var pixels = new byte[count];
            for (var i = 0; i < count; i++)
            {
                pixels[i] = index[Key(rgba, i * 4)];
            }

            yield return new(3, 1, pixels, palette, translucent > 0 ? transparency : null);
        }
    }

    // Alpha in the top byte, so ordering by the key orders by alpha first.
    static uint Key(byte[] rgba, int offset) =>
        ((uint)rgba[offset + 3] << 24) | ((uint)rgba[offset] << 16) | ((uint)rgba[offset + 1] << 8) | rgba[offset + 2];

    static byte[] Assemble(int width, int height, Layout layout, byte[] compressed)
    {
        using var output = new MemoryStream();
        output.Write(signature, 0, signature.Length);

        var header = new byte[13];
        BigEndian(header, 0, (uint)width);
        BigEndian(header, 4, (uint)height);
        // Bit depth 8, the layout's colour type, deflate, adaptive filtering, no interlace.
        header[8] = 8;
        header[9] = layout.ColourType;
        WriteChunk(output, "IHDR", header);

        // 96 DPI (3780 pixels per metre), so System.Drawing and WPF draw the image at its pixel size.
        var physical = new byte[9];
        BigEndian(physical, 0, 3780);
        BigEndian(physical, 4, 3780);
        physical[8] = 1;
        WriteChunk(output, "pHYs", physical);

        if (layout.Palette is not null)
        {
            WriteChunk(output, "PLTE", layout.Palette);
        }

        if (layout.Transparency is not null)
        {
            WriteChunk(output, "tRNS", layout.Transparency);
        }

        WriteChunk(output, "IDAT", compressed);
        WriteChunk(output, "IEND", []);
        return output.ToArray();
    }

    // With type -1 each row gets the filter whose output has the smallest sum of absolute (signed) bytes,
    // the usual heuristic for picking what compresses best; otherwise every row gets the given filter.
    static byte[] Filter(byte[] pixels, int stride, int height, int bytesPerPixel, int fixedType)
    {
        var result = new byte[(stride + 1) * height];
        var candidate = new byte[stride];
        var best = new byte[stride];
        var first = fixedType < 0 ? 0 : fixedType;
        var last = fixedType < 0 ? 4 : fixedType;
        for (var y = 0; y < height; y++)
        {
            var row = y * stride;
            var previous = row - stride;
            var bestType = 0;
            var bestScore = long.MaxValue;
            for (var type = first; type <= last; type++)
            {
                long score = 0;
                for (var x = 0; x < stride; x++)
                {
                    int left = 0, up = 0, upLeft = 0;
                    if (x >= bytesPerPixel)
                    {
                        left = pixels[row + x - bytesPerPixel];
                    }

                    if (y > 0)
                    {
                        up = pixels[previous + x];
                        if (x >= bytesPerPixel)
                        {
                            upLeft = pixels[previous + x - bytesPerPixel];
                        }
                    }

                    var value = pixels[row + x];
                    var filtered = type switch
                    {
                        1 => value - left,
                        2 => value - up,
                        3 => value - (left + up) / 2,
                        4 => value - Paeth(left, up, upLeft),
                        _ => value
                    };
                    var filteredByte = (byte)filtered;
                    candidate[x] = filteredByte;
                    score += Math.Abs((int)(sbyte)filteredByte);
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    bestType = type;
                    (best, candidate) = (candidate, best);
                }
            }

            var target = y * (stride + 1);
            result[target] = (byte)bestType;
            Array.Copy(best, 0, result, target + 1, stride);
        }

        return result;
    }

    static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb &&
            pa <= pc)
        {
            return a;
        }

        if (pb <= pc)
        {
            return b;
        }

        return c;
    }

    static void WriteChunk(Stream output, string type, byte[] data)
    {
        var length = new byte[4];
        BigEndian(length, 0, (uint)data.Length);
        output.Write(length, 0, 4);

        var typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes, 0, 4);
        output.Write(data, 0, data.Length);

        var crc = Crc32.Update(Crc32.Update(0xFFFFFFFF, typeBytes), data) ^ 0xFFFFFFFF;
        var crcBytes = new byte[4];
        BigEndian(crcBytes, 0, crc);
        output.Write(crcBytes, 0, 4);
    }

    static void BigEndian(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }
}

static class Crc32
{
    static readonly uint[] table = BuildTable();

    static uint[] BuildTable()
    {
        var result = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                if ((c & 1) != 0)
                {
                    c = 0xEDB88320 ^ (c >> 1);
                }
                else
                {
                    c >>= 1;
                }
            }

            result[n] = c;
        }

        return result;
    }

    public static uint Update(uint crc, byte[] data)
    {
        foreach (var b in data)
        {
            crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }
}

/// <summary>
/// A zlib stream (RFC 1950) holding one deflate block (RFC 1951): LZ77 with lazy matching, then whichever of
/// the fixed Huffman codes or codes built for the data (written in the block's header) is smaller.
/// </summary>
static class Zlib
{
    const int windowSize = 32768;
    const int minMatch = 3;
    const int maxMatch = 258;
    const int maxChain = 256;
    const int hashSize = 1 << 15;

    // A match this long is taken without looking further down the chain, as zlib's nice_length: longer
    // ones save little, and looking for them is most of the time spent on a large raster.
    const int niceLength = 128;

    // A three byte match further back than this costs more than its three literals, as zlib also judges.
    const int tooFar = 4096;

    static readonly int[] lengthBase = [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
    static readonly int[] lengthExtra = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];
    static readonly int[] distanceBase = [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];
    static readonly int[] distanceExtra = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];

    // The fixed codes (RFC 1951 3.2.6) as code lengths, from which the canonical construction gives the
    // codes the RFC lists.
    static readonly int[] fixedLiteralLengths = FixedLiteralLengths();
    static readonly int[] fixedDistanceLengths = Enumerable.Repeat(5, 30).ToArray();

    // The order the code length code's lengths are written in (RFC 1951 3.2.7).
    static readonly int[] codeLengthOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    static int[] FixedLiteralLengths()
    {
        var lengths = new int[288];
        for (var i = 0; i < 288; i++)
        {
            lengths[i] = i switch
            {
                <= 143 => 8,
                <= 255 => 9,
                <= 279 => 7,
                _ => 8
            };
        }

        return lengths;
    }

    public static byte[] Compress(byte[] data)
    {
        var (matchLengths, values, count) = Tokenize(data);

        var literalFrequencies = new int[286];
        var distanceFrequencies = new int[30];
        for (var i = 0; i < count; i++)
        {
            if (matchLengths[i] == 0)
            {
                literalFrequencies[values[i]]++;
                continue;
            }

            literalFrequencies[257 + LengthCode(matchLengths[i])]++;
            distanceFrequencies[DistanceCode(values[i])]++;
        }

        literalFrequencies[256]++;

        var literalLengths = Huffman.Lengths(literalFrequencies, 15);
        var distanceLengths = Huffman.Lengths(distanceFrequencies, 15);
        var header = new DynamicHeader(literalLengths, distanceLengths);
        // The extra bits of lengths and distances are the same either way, so they are left out.
        var dynamicBits = header.Bits + Cost(literalFrequencies, literalLengths) + Cost(distanceFrequencies, distanceLengths);
        var fixedBits = Cost(literalFrequencies, fixedLiteralLengths) + Cost(distanceFrequencies, fixedDistanceLengths);

        var writer = new BitWriter();
        // CMF: deflate with a 32K window. FLG: no dictionary, check bits making CMF*256+FLG a multiple of 31.
        writer.WriteByte(0x78);
        writer.WriteByte(0x01);

        // BFINAL=1, then BTYPE: 10 for codes in the header, 01 for the fixed codes.
        writer.WriteBits(1, 1);
        if (dynamicBits < fixedBits)
        {
            writer.WriteBits(2, 2);
            header.Write(writer);
            WriteTokens(writer, matchLengths, values, count, literalLengths, distanceLengths);
        }
        else
        {
            writer.WriteBits(1, 2);
            WriteTokens(writer, matchLengths, values, count, fixedLiteralLengths, fixedDistanceLengths);
        }

        writer.Flush();

        var adler = Adler32(data);
        writer.WriteByte((byte)(adler >> 24));
        writer.WriteByte((byte)(adler >> 16));
        writer.WriteByte((byte)(adler >> 8));
        writer.WriteByte((byte)adler);
        return writer.ToArray();
    }

    // LZ77 with lazy matching: a match is put off by one byte when the next byte starts a longer one. Each
    // token is a literal (length 0, value the byte) or a match (its length, value the distance).
    static (int[] Lengths, int[] Values, int Count) Tokenize(byte[] data)
    {
        var length = data.Length;
        var lengths = new int[length];
        var values = new int[length];
        var count = 0;

        var head = new int[hashSize];
        for (var i = 0; i < head.Length; i++)
        {
            head[i] = -1;
        }

        var previous = new int[windowSize];

        int Hash(int position) =>
            ((data[position] << 10) ^ (data[position + 1] << 5) ^ data[position + 2]) & (hashSize - 1);

        void Insert(int position)
        {
            if (position + minMatch > length)
            {
                return;
            }

            var hash = Hash(position);
            previous[position & (windowSize - 1)] = head[hash];
            head[hash] = position;
        }

        (int Length, int Distance) Longest(int position)
        {
            if (position + minMatch > length)
            {
                return (0, 0);
            }

            var bestLength = 0;
            var bestDistance = 0;
            var limit = Math.Min(maxMatch, length - position);
            var candidate = head[Hash(position)];
            var chain = maxChain;
            // Chains only ever step back, and a slot is only reused by a position a full window later, so
            // stopping at the window edge never follows a stale link.
            while (candidate >= 0 &&
                   position - candidate <= windowSize &&
                   chain-- > 0)
            {
                var matched = 0;
                while (matched < limit &&
                       data[candidate + matched] == data[position + matched])
                {
                    matched++;
                }

                if (matched > bestLength)
                {
                    bestLength = matched;
                    bestDistance = position - candidate;
                    if (matched == limit ||
                        matched >= niceLength)
                    {
                        break;
                    }
                }

                candidate = previous[candidate & (windowSize - 1)];
            }

            if (bestLength < minMatch ||
                (bestLength == minMatch && bestDistance > tooFar))
            {
                return (0, 0);
            }

            return (bestLength, bestDistance);
        }

        var index = 0;
        while (index < length)
        {
            var (matchLength, distance) = Longest(index);
            Insert(index);
            if (matchLength > 0 &&
                matchLength < maxMatch &&
                Longest(index + 1).Length > matchLength)
            {
                lengths[count] = 0;
                values[count++] = data[index];
                index++;
                continue;
            }

            if (matchLength > 0)
            {
                lengths[count] = matchLength;
                values[count++] = distance;
                for (var i = 1; i < matchLength; i++)
                {
                    Insert(index + i);
                }

                index += matchLength;
                continue;
            }

            lengths[count] = 0;
            values[count++] = data[index];
            index++;
        }

        return (lengths, values, count);
    }

    static long Cost(int[] frequencies, int[] lengths)
    {
        long bits = 0;
        for (var i = 0; i < frequencies.Length; i++)
        {
            bits += (long)frequencies[i] * lengths[i];
        }

        return bits;
    }

    static void WriteTokens(BitWriter writer, int[] matchLengths, int[] values, int count, int[] literalLengths, int[] distanceLengths)
    {
        var literalCodes = Huffman.Codes(literalLengths);
        var distanceCodes = Huffman.Codes(distanceLengths);
        for (var i = 0; i < count; i++)
        {
            if (matchLengths[i] == 0)
            {
                writer.WriteCode(literalCodes[values[i]], literalLengths[values[i]]);
                continue;
            }

            var lengthCode = LengthCode(matchLengths[i]);
            writer.WriteCode(literalCodes[257 + lengthCode], literalLengths[257 + lengthCode]);
            writer.WriteBits(matchLengths[i] - lengthBase[lengthCode], lengthExtra[lengthCode]);

            var distanceCode = DistanceCode(values[i]);
            writer.WriteCode(distanceCodes[distanceCode], distanceLengths[distanceCode]);
            writer.WriteBits(values[i] - distanceBase[distanceCode], distanceExtra[distanceCode]);
        }

        // End of block.
        writer.WriteCode(literalCodes[256], literalLengths[256]);
    }

    static int LengthCode(int length)
    {
        var code = lengthBase.Length - 1;
        while (lengthBase[code] > length)
        {
            code--;
        }

        return code;
    }

    static int DistanceCode(int distance)
    {
        var code = distanceBase.Length - 1;
        while (distanceBase[code] > distance)
        {
            code--;
        }

        return code;
    }

    static uint Adler32(byte[] data)
    {
        uint a = 1;
        uint b = 0;
        foreach (var value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }

        return (b << 16) | a;
    }

    /// <summary>
    /// The header of a block with its own codes (RFC 1951 3.2.7): the literal/length and distance code
    /// lengths, run-length encoded, and written with a third code built for those runs.
    /// </summary>
    sealed class DynamicHeader
    {
        readonly int literalCount;
        readonly int distanceCount;
        readonly int codeLengthCount;
        readonly List<(int Symbol, int Extra)> runs = [];
        readonly int[] codeLengthLengths;

        public DynamicHeader(int[] literalLengths, int[] distanceLengths)
        {
            literalCount = literalLengths.Length;
            while (literalCount > 257 &&
                   literalLengths[literalCount - 1] == 0)
            {
                literalCount--;
            }

            distanceCount = distanceLengths.Length;
            while (distanceCount > 1 &&
                   distanceLengths[distanceCount - 1] == 0)
            {
                distanceCount--;
            }

            // One sequence: runs may cross from the literal/length lengths into the distance lengths.
            var lengths = literalLengths.Take(literalCount).Concat(distanceLengths.Take(distanceCount)).ToArray();
            var index = 0;
            while (index < lengths.Length)
            {
                var value = lengths[index];
                var run = 1;
                while (index + run < lengths.Length &&
                       lengths[index + run] == value)
                {
                    run++;
                }

                index += run;
                if (value == 0)
                {
                    // 18: 11-138 zeros, 17: 3-10 zeros.
                    while (run >= 11)
                    {
                        var take = Math.Min(run, 138);
                        runs.Add((18, take - 11));
                        run -= take;
                    }

                    if (run >= 3)
                    {
                        runs.Add((17, run - 3));
                        run = 0;
                    }
                }
                else
                {
                    // The length once, then 16: the previous length 3-6 more times.
                    runs.Add((value, 0));
                    run--;
                    while (run >= 3)
                    {
                        var take = Math.Min(run, 6);
                        runs.Add((16, take - 3));
                        run -= take;
                    }
                }

                for (; run > 0; run--)
                {
                    runs.Add((value, 0));
                }
            }

            var frequencies = new int[19];
            foreach (var (symbol, _) in runs)
            {
                frequencies[symbol]++;
            }

            codeLengthLengths = Huffman.Lengths(frequencies, 7);
            codeLengthCount = 19;
            while (codeLengthCount > 4 &&
                   codeLengthLengths[codeLengthOrder[codeLengthCount - 1]] == 0)
            {
                codeLengthCount--;
            }

            Bits = 5 + 5 + 4 + 3 * codeLengthCount;
            foreach (var (symbol, _) in runs)
            {
                Bits += codeLengthLengths[symbol] + ExtraBits(symbol);
            }
        }

        public long Bits { get; }

        static int ExtraBits(int symbol) =>
            symbol switch
            {
                16 => 2,
                17 => 3,
                18 => 7,
                _ => 0
            };

        public void Write(BitWriter writer)
        {
            writer.WriteBits(literalCount - 257, 5);
            writer.WriteBits(distanceCount - 1, 5);
            writer.WriteBits(codeLengthCount - 4, 4);
            for (var i = 0; i < codeLengthCount; i++)
            {
                writer.WriteBits(codeLengthLengths[codeLengthOrder[i]], 3);
            }

            var codes = Huffman.Codes(codeLengthLengths);
            foreach (var (symbol, extra) in runs)
            {
                writer.WriteCode(codes[symbol], codeLengthLengths[symbol]);
                writer.WriteBits(extra, ExtraBits(symbol));
            }
        }
    }

    internal sealed class BitWriter
    {
        readonly MemoryStream output = new();
        ulong buffer;
        int count;

        // Deflate packs data least significant bit first.
        public void WriteBits(int value, int bits)
        {
            buffer |= (ulong)(uint)value << count;
            count += bits;
            while (count >= 8)
            {
                output.WriteByte((byte)buffer);
                buffer >>= 8;
                count -= 8;
            }
        }

        // Huffman codes are packed most significant bit first.
        public void WriteCode(int code, int bits)
        {
            var reversed = 0;
            for (var i = 0; i < bits; i++)
            {
                reversed = (reversed << 1) | (code & 1);
                code >>= 1;
            }

            WriteBits(reversed, bits);
        }

        public void WriteByte(byte value) =>
            WriteBits(value, 8);

        public void Flush()
        {
            if (count > 0)
            {
                WriteBits(0, 8 - count);
            }
        }

        public byte[] ToArray() =>
            output.ToArray();
    }
}

/// <summary>Huffman codes for deflate: code lengths from symbol frequencies, and canonical codes from those.</summary>
static class Huffman
{
    /// <summary>
    /// Code lengths of at most <paramref name="limit"/> bits for symbols with the given frequencies, 0 for an
    /// unused symbol. At least two symbols get a code, as decoders need a complete code: an unused one is
    /// added when fewer are used. Ties are broken by symbol, so the result depends only on the frequencies.
    /// </summary>
    public static int[] Lengths(int[] frequencies, int limit)
    {
        var weights = (int[])frequencies.Clone();
        var used = weights.Count(_ => _ > 0);
        for (var symbol = 0; used < 2 && symbol < weights.Length; symbol++)
        {
            if (weights[symbol] == 0)
            {
                weights[symbol] = 1;
                used++;
            }
        }

        var leaves = Enumerable.Range(0, weights.Length)
            .Where(_ => weights[_] > 0)
            .OrderBy(_ => weights[_])
            .ThenBy(_ => _)
            .ToArray();

        // Two queues: the sorted leaves, and the internal nodes, which are made in increasing weight. Each
        // step joins the two lightest, a leaf first on a tie.
        var nodeCount = leaves.Length * 2 - 1;
        var weight = new long[nodeCount];
        var parent = new int[nodeCount];
        for (var i = 0; i < leaves.Length; i++)
        {
            weight[i] = weights[leaves[i]];
        }

        var nextLeaf = 0;
        var nextNode = leaves.Length;
        var nextFree = leaves.Length;
        int Lightest()
        {
            if (nextLeaf < leaves.Length &&
                (nextNode == nextFree || weight[nextLeaf] <= weight[nextNode]))
            {
                return nextLeaf++;
            }

            return nextNode++;
        }

        while (nextFree < nodeCount)
        {
            var first = Lightest();
            var second = Lightest();
            weight[nextFree] = weight[first] + weight[second];
            parent[first] = nextFree;
            parent[second] = nextFree;
            nextFree++;
        }

        // A node's parent is made after it, so depths fill in from the root down.
        var depth = new int[nodeCount];
        for (var i = nodeCount - 2; i >= 0; i--)
        {
            depth[i] = depth[parent[i]] + 1;
        }

        var lengths = new int[weights.Length];
        var longest = 0;
        for (var i = 0; i < leaves.Length; i++)
        {
            lengths[leaves[i]] = depth[i];
            longest = Math.Max(longest, depth[i]);
        }

        if (longest > limit)
        {
            Limit(lengths, leaves, limit);
        }

        return lengths;
    }

    // Too long a code: cap the lengths at the limit, then restore the Kraft equality by lengthening shorter
    // codes, and hand the lengths back out with the longest to the rarest symbols (as miniz does).
    static void Limit(int[] lengths, int[] leaves, int limit)
    {
        var counts = new int[limit + 1];
        foreach (var leaf in leaves)
        {
            counts[Math.Min(lengths[leaf], limit)]++;
        }

        long total = 0;
        for (var length = 1; length <= limit; length++)
        {
            total += (long)counts[length] << (limit - length);
        }

        while (total != 1L << limit)
        {
            counts[limit]--;
            for (var length = limit - 1; length > 0; length--)
            {
                if (counts[length] != 0)
                {
                    counts[length]--;
                    counts[length + 1] += 2;
                    break;
                }
            }

            total--;
        }

        var next = 0;
        for (var length = limit; length > 0; length--)
        {
            for (var i = 0; i < counts[length]; i++)
            {
                lengths[leaves[next++]] = length;
            }
        }
    }

    /// <summary>The canonical codes for the given lengths (RFC 1951 3.2.2).</summary>
    public static int[] Codes(int[] lengths)
    {
        var longest = lengths.Max();
        var counts = new int[longest + 1];
        foreach (var length in lengths)
        {
            if (length > 0)
            {
                counts[length]++;
            }
        }

        var next = new int[longest + 1];
        var code = 0;
        for (var length = 1; length <= longest; length++)
        {
            code = (code + counts[length - 1]) << 1;
            next[length] = code;
        }

        var codes = new int[lengths.Length];
        for (var symbol = 0; symbol < lengths.Length; symbol++)
        {
            if (lengths[symbol] > 0)
            {
                codes[symbol] = next[lengths[symbol]]++;
            }
        }

        return codes;
    }
}
