using System;
using System.Collections.Generic;
using System.Text;

namespace AbletonManager
{
    /// <summary>
    /// A QR code for one short string — the phone pairing link (see MobileServer). Byte mode,
    /// error correction level M, versions 1 to 10 (up to 213 bytes, far more than a link with a
    /// token needs). Written here rather than taken from a library: the program is one
    /// executable built by the csc that comes with Windows, and a QR encoder is a few hundred
    /// lines. The algorithm follows ISO/IEC 18004 the way Project Nayuki's reference encoder
    /// lays it out.
    /// </summary>
    public sealed class QrCode
    {
        public readonly int Size;
        readonly bool[,] _dark;
        readonly bool[,] _fn;

        /// <summary>Whether the module at column x, row y is dark.</summary>
        public bool this[int x, int y] { get { return _dark[y, x]; } }

        // Level M, indexed by version (0 unused).
        static readonly int[] EccPerBlock = { -1, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 };
        static readonly int[] Blocks = { -1, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };
        const int MaxVersion = 10;

        public static QrCode Encode(string text)
        {
            byte[] data = Encoding.UTF8.GetBytes(text ?? "");
            for (int ver = 1; ver <= MaxVersion; ver++)
            {
                int cap = DataCodewords(ver);
                int countBits = ver < 10 ? 8 : 16;
                if (4 + countBits + data.Length * 8 <= cap * 8) return new QrCode(ver, data);
            }
            throw new ArgumentException("Text is too long for a QR code: " + data.Length + " bytes");
        }

        QrCode(int ver, byte[] data)
        {
            Size = ver * 4 + 17;
            _dark = new bool[Size, Size];
            _fn = new bool[Size, Size];

            DrawFunctionPatterns(ver);
            byte[] all = AddEcc(ver, Codewords(ver, data));
            DrawCodewords(all);

            int best = 0, bestPenalty = int.MaxValue;
            for (int m = 0; m < 8; m++)
            {
                ApplyMask(m);
                DrawFormat(m);
                int p = Penalty();
                if (p < bestPenalty) { best = m; bestPenalty = p; }
                ApplyMask(m);   // XOR again undoes it
            }
            ApplyMask(best);
            DrawFormat(best);
        }

        // ---------------------------------------------------------------- capacity

        static int RawDataModules(int ver)
        {
            int result = (16 * ver + 128) * ver + 64;
            if (ver >= 2)
            {
                int numAlign = ver / 7 + 2;
                result -= (25 * numAlign - 10) * numAlign - 55;
                if (ver >= 7) result -= 36;
            }
            return result;
        }

        static int DataCodewords(int ver)
        {
            return RawDataModules(ver) / 8 - EccPerBlock[ver] * Blocks[ver];
        }

        // ---------------------------------------------------------------- data

        static byte[] Codewords(int ver, byte[] data)
        {
            List<bool> bits = new List<bool>();
            Append(bits, 4, 4);                                   // byte mode
            Append(bits, data.Length, ver < 10 ? 8 : 16);
            foreach (byte b in data) Append(bits, b, 8);

            int capBits = DataCodewords(ver) * 8;
            Append(bits, 0, Math.Min(4, capBits - bits.Count));   // terminator
            Append(bits, 0, (8 - bits.Count % 8) % 8);
            for (int pad = 0xEC; bits.Count < capBits; pad ^= 0xEC ^ 0x11) Append(bits, pad, 8);

            byte[] result = new byte[bits.Count / 8];
            for (int i = 0; i < bits.Count; i++)
                if (bits[i]) result[i >> 3] |= (byte)(0x80 >> (i & 7));
            return result;
        }

        static void Append(List<bool> bits, int value, int len)
        {
            for (int i = len - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }

        static byte[] AddEcc(int ver, byte[] data)
        {
            int numBlocks = Blocks[ver];
            int eccLen = EccPerBlock[ver];
            int raw = RawDataModules(ver) / 8;
            int numShort = numBlocks - raw % numBlocks;
            int shortLen = raw / numBlocks;

            byte[] divisor = RsDivisor(eccLen);
            List<byte[]> blocks = new List<byte[]>();
            for (int i = 0, k = 0; i < numBlocks; i++)
            {
                int datLen = shortLen - eccLen + (i < numShort ? 0 : 1);
                byte[] dat = new byte[datLen];
                Array.Copy(data, k, dat, 0, datLen);
                k += datLen;
                byte[] ecc = RsRemainder(dat, divisor);

                byte[] block = new byte[shortLen + 1];
                Array.Copy(dat, 0, block, 0, datLen);
                // Short blocks carry a dummy byte at datLen, skipped when interleaving.
                Array.Copy(ecc, 0, block, block.Length - eccLen, eccLen);
                blocks.Add(block);
            }

            List<byte> result = new List<byte>(raw);
            for (int i = 0; i < shortLen + 1; i++)
                for (int j = 0; j < blocks.Count; j++)
                    if (i != shortLen - eccLen || j >= numShort) result.Add(blocks[j][i]);
            return result.ToArray();
        }

        static byte[] RsDivisor(int degree)
        {
            byte[] result = new byte[degree];
            result[degree - 1] = 1;
            int root = 1;
            for (int i = 0; i < degree; i++)
            {
                for (int j = 0; j < degree; j++)
                {
                    result[j] = (byte)Mul(result[j], root);
                    if (j + 1 < degree) result[j] ^= result[j + 1];
                }
                root = Mul(root, 0x02);
            }
            return result;
        }

        static byte[] RsRemainder(byte[] data, byte[] divisor)
        {
            byte[] result = new byte[divisor.Length];
            foreach (byte b in data)
            {
                int factor = b ^ result[0];
                Array.Copy(result, 1, result, 0, result.Length - 1);
                result[result.Length - 1] = 0;
                for (int i = 0; i < result.Length; i++) result[i] ^= (byte)Mul(divisor[i], factor);
            }
            return result;
        }

        static int Mul(int x, int y)
        {
            int z = 0;
            for (int i = 7; i >= 0; i--)
            {
                z = (z << 1) ^ ((z >> 7) * 0x11D);
                z ^= ((y >> i) & 1) * x;
            }
            return z & 0xFF;
        }

        // ---------------------------------------------------------------- drawing

        void Set(int x, int y, bool dark)
        {
            _dark[y, x] = dark;
            _fn[y, x] = true;
        }

        void DrawFunctionPatterns(int ver)
        {
            for (int i = 0; i < Size; i++)
            {
                Set(6, i, i % 2 == 0);
                Set(i, 6, i % 2 == 0);
            }

            Finder(3, 3);
            Finder(Size - 4, 3);
            Finder(3, Size - 4);

            int[] pos = AlignmentPositions(ver);
            int n = pos.Length;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    if ((i == 0 && j == 0) || (i == 0 && j == n - 1) || (i == n - 1 && j == 0)) continue;
                    for (int dy = -2; dy <= 2; dy++)
                        for (int dx = -2; dx <= 2; dx++)
                            Set(pos[i] + dx, pos[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
                }

            DrawFormat(0);   // reserves the cells; redrawn with the real mask later

            if (ver >= 7)
            {
                int rem = ver;
                for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
                int bits = ver << 12 | rem;
                for (int i = 0; i < 18; i++)
                {
                    bool bit = ((bits >> i) & 1) != 0;
                    int a = Size - 11 + i % 3, b = i / 3;
                    Set(a, b, bit);
                    Set(b, a, bit);
                }
            }
        }

        void Finder(int x, int y)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int xx = x + dx, yy = y + dy;
                    if (xx < 0 || xx >= Size || yy < 0 || yy >= Size) continue;
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    Set(xx, yy, d != 2 && d != 4);
                }
        }

        int[] AlignmentPositions(int ver)
        {
            if (ver == 1) return new int[0];
            int numAlign = ver / 7 + 2;
            int step = (ver * 4 + numAlign * 2 + 1) / (numAlign * 2 - 2) * 2;
            int[] result = new int[numAlign];
            result[0] = 6;
            for (int i = numAlign - 1, p = Size - 7; i >= 1; i--, p -= step) result[i] = p;
            return result;
        }

        void DrawFormat(int mask)
        {
            int data = (0 << 3) | mask;      // level M = 00
            int rem = data;
            for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
            int bits = (data << 10 | rem) ^ 0x5412;

            for (int i = 0; i <= 5; i++) Set(8, i, Bit(bits, i));
            Set(8, 7, Bit(bits, 6));
            Set(8, 8, Bit(bits, 7));
            Set(7, 8, Bit(bits, 8));
            for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(bits, i));

            for (int i = 0; i < 8; i++) Set(Size - 1 - i, 8, Bit(bits, i));
            for (int i = 8; i < 15; i++) Set(8, Size - 15 + i, Bit(bits, i));
            Set(8, Size - 8, true);
        }

        static bool Bit(int x, int i) { return ((x >> i) & 1) != 0; }

        void DrawCodewords(byte[] data)
        {
            int i = 0;
            for (int right = Size - 1; right >= 1; right -= 2)
            {
                if (right == 6) right = 5;
                for (int vert = 0; vert < Size; vert++)
                    for (int j = 0; j < 2; j++)
                    {
                        int x = right - j;
                        bool upward = ((right + 1) & 2) == 0;
                        int y = upward ? Size - 1 - vert : vert;
                        if (!_fn[y, x] && i < data.Length * 8)
                        {
                            _dark[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                            i++;
                        }
                    }
            }
        }

        void ApplyMask(int mask)
        {
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                {
                    if (_fn[y, x]) continue;
                    bool invert;
                    switch (mask)
                    {
                        case 0: invert = (x + y) % 2 == 0; break;
                        case 1: invert = y % 2 == 0; break;
                        case 2: invert = x % 3 == 0; break;
                        case 3: invert = (x + y) % 3 == 0; break;
                        case 4: invert = (x / 3 + y / 2) % 2 == 0; break;
                        case 5: invert = x * y % 2 + x * y % 3 == 0; break;
                        case 6: invert = (x * y % 2 + x * y % 3) % 2 == 0; break;
                        default: invert = ((x + y) % 2 + x * y % 3) % 2 == 0; break;
                    }
                    if (invert) _dark[y, x] = !_dark[y, x];
                }
        }

        /// <summary>The standard's four penalty rules, close enough to pick a mask a camera
        /// reads easily.</summary>
        int Penalty()
        {
            int result = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int a = 0; a < Size; a++)
                {
                    int run = 0;
                    bool prev = false;
                    for (int b = 0; b < Size; b++)
                    {
                        bool c = pass == 0 ? _dark[a, b] : _dark[b, a];
                        if (b > 0 && c == prev) run++;
                        else { if (run >= 5) result += run - 2; run = 1; prev = c; }
                    }
                    if (run >= 5) result += run - 2;

                    // 1:1:3:1:1 finder look-alike with four light modules on one side
                    for (int b = 0; b + 10 < Size; b++)
                    {
                        bool m1 = true, m2 = true;
                        for (int k = 0; k < 11; k++)
                        {
                            bool c = pass == 0 ? _dark[a, b + k] : _dark[b + k, a];
                            if (c != Look1[k]) m1 = false;
                            if (c != Look2[k]) m2 = false;
                        }
                        if (m1) result += 40;
                        if (m2) result += 40;
                    }
                }

            for (int y = 0; y < Size - 1; y++)
                for (int x = 0; x < Size - 1; x++)
                {
                    bool c = _dark[y, x];
                    if (c == _dark[y, x + 1] && c == _dark[y + 1, x] && c == _dark[y + 1, x + 1]) result += 3;
                }

            int dark = 0;
            foreach (bool c in _dark) if (c) dark++;
            int total = Size * Size;
            int k2 = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
            result += Math.Max(0, k2) * 10;
            return result;
        }

        static readonly bool[] Look1 = { true, false, true, true, true, false, true, false, false, false, false };
        static readonly bool[] Look2 = { false, false, false, false, true, false, true, true, true, false, true };
    }
}
