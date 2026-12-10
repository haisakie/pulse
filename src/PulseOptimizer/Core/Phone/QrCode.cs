using System.Text;

namespace Pulse.Core.Phone;

/// <summary>
/// A small QR code maker for the phone pairing code (byte mode, error correction level M, versions 1 to 10, which is
/// up to 213 bytes: plenty for a link). Follows ISO/IEC 18004: Reed-Solomon error correction over GF(256), the eight
/// masks, and the one with the lowest penalty is kept. Checked against a real decoder (see QrCodeTests).
/// </summary>
public static class QrCode
{
    static readonly int[] EccPerBlock = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 };
    static readonly int[] Blocks = { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };
    static readonly int[][] Align =
    {
        null, Array.Empty<int>(), new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 }, new[] { 6, 34 },
        new[] { 6, 22, 38 }, new[] { 6, 24, 42 }, new[] { 6, 26, 46 }, new[] { 6, 28, 50 },
    };

    static int RawModules(int v)
    {
        int r = (16 * v + 128) * v + 64;
        if (v >= 2)
        {
            int n = v / 7 + 2;
            r -= (25 * n - 10) * n - 55;
            if (v >= 7) r -= 36;
        }
        return r;
    }

    static int DataCodewords(int v) => RawModules(v) / 8 - EccPerBlock[v] * Blocks[v];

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

    static int[] Divisor(int degree)
    {
        var res = new int[degree];
        res[degree - 1] = 1;
        int root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                res[j] = Mul(res[j], root);
                if (j + 1 < degree) res[j] ^= res[j + 1];
            }
            root = Mul(root, 2);
        }
        return res;
    }

    static int[] Remainder(IReadOnlyList<int> data, int[] div)
    {
        var res = new List<int>(new int[div.Length]);
        foreach (var b in data)
        {
            int f = b ^ res[0];
            res.RemoveAt(0);
            res.Add(0);
            for (int i = 0; i < res.Count; i++) res[i] ^= Mul(div[i], f);
        }
        return res.ToArray();
    }

    /// <summary>The version used for some text (1..10), or 0 when it's too long.</summary>
    public static int VersionFor(string text)
    {
        int len = Encoding.UTF8.GetByteCount(text);
        for (int v = 1; v <= 10; v++)
            if (4 + (v < 10 ? 8 : 16) + 8 * len <= DataCodewords(v) * 8) return v;
        return 0;
    }

    /// <summary>The QR code's modules: [y, x], true = dark. No quiet zone (leave 4 modules of white around it).</summary>
    public static bool[,] Encode(string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        int v = VersionFor(text);
        if (v == 0) throw new ArgumentException("Too long for a QR code here.", nameof(text));

        var bits = new List<int>();
        void Append(int val, int n) { for (int i = n - 1; i >= 0; i--) bits.Add((val >> i) & 1); }
        Append(4, 4);
        Append(data.Length, v < 10 ? 8 : 16);
        foreach (var b in data) Append(b, 8);
        int cap = DataCodewords(v) * 8;
        Append(0, Math.Min(4, cap - bits.Count));
        Append(0, ((-bits.Count) % 8 + 8) % 8);
        for (int pad = 0xEC; bits.Count < cap; pad ^= 0xEC ^ 0x11) Append(pad, 8);
        var cw = new List<int>();
        for (int i = 0; i < bits.Count; i += 8)
        {
            int b = 0;
            for (int j = 0; j < 8; j++) b = (b << 1) | bits[i + j];
            cw.Add(b);
        }

        // Blocks, each with its error correction, then interleaved.
        int nb = Blocks[v], ecl = EccPerBlock[v], raw = RawModules(v) / 8;
        int shortBlocks = nb - raw % nb, shortLen = raw / nb;
        var div = Divisor(ecl);
        var blocks = new List<List<int>>();
        int k = 0;
        for (int i = 0; i < nb; i++)
        {
            int dl = shortLen - ecl + (i < shortBlocks ? 0 : 1);
            var d = cw.GetRange(k, dl);
            k += dl;
            var e = Remainder(d, div);
            if (i < shortBlocks) d.Add(0);
            d.AddRange(e);
            blocks.Add(d);
        }
        var output = new List<int>();
        for (int i = 0; i < blocks[0].Count; i++)
            for (int j = 0; j < blocks.Count; j++)
                if (i != shortLen - ecl || j >= shortBlocks) output.Add(blocks[j][i]);

        int size = v * 4 + 17;
        var mod = new bool[size, size];
        var fn = new bool[size, size];
        void SetF(int x, int y, bool d) { mod[y, x] = d; fn[y, x] = true; }

        for (int i = 0; i < size; i++) { SetF(6, i, i % 2 == 0); SetF(i, 6, i % 2 == 0); }
        void Finder(int cx, int cy)
        {
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || x >= size || y < 0 || y >= size) continue;
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    SetF(x, y, d != 2 && d != 4);
                }
        }
        Finder(3, 3); Finder(size - 4, 3); Finder(3, size - 4);
        var al = Align[v];
        int na = al.Length;
        for (int i = 0; i < na; i++)
            for (int j = 0; j < na; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == na - 1) || (i == na - 1 && j == 0)) continue;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                        SetF(al[i] + dx, al[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }

        void DrawFormat(int mask)
        {
            int d = mask;                         // level M is 00
            int r = d;
            for (int i = 0; i < 10; i++) r = (r << 1) ^ ((r >> 9) * 0x537);
            int b = ((d << 10) | r) ^ 0x5412;
            bool Bit(int i) => ((b >> i) & 1) != 0;
            for (int i = 0; i < 6; i++) SetF(8, i, Bit(i));
            SetF(8, 7, Bit(6)); SetF(8, 8, Bit(7)); SetF(7, 8, Bit(8));
            for (int i = 9; i < 15; i++) SetF(14 - i, 8, Bit(i));
            for (int i = 0; i < 8; i++) SetF(size - 1 - i, 8, Bit(i));
            for (int i = 8; i < 15; i++) SetF(8, size - 15 + i, Bit(i));
            SetF(8, size - 8, true);
        }
        DrawFormat(0);
        if (v >= 7)
        {
            int r = v;
            for (int i = 0; i < 12; i++) r = (r << 1) ^ ((r >> 11) * 0x1F25);
            int b = (v << 12) | r;
            for (int i = 0; i < 18; i++)
            {
                bool bit = ((b >> i) & 1) != 0;
                int a = size - 11 + i % 3, c = i / 3;
                SetF(a, c, bit); SetF(c, a, bit);
            }
        }

        // The data, in the zigzag order.
        int bi = 0;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool up = ((right + 1) & 2) == 0;
                    int y = up ? size - 1 - vert : vert;
                    if (!fn[y, x] && bi < output.Count * 8)
                    {
                        mod[y, x] = ((output[bi >> 3] >> (7 - (bi & 7))) & 1) == 1;
                        bi++;
                    }
                }
        }

        void ApplyMask(int m)
        {
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    if (fn[y, x]) continue;
                    bool inv = m switch
                    {
                        0 => (x + y) % 2 == 0,
                        1 => y % 2 == 0,
                        2 => x % 3 == 0,
                        3 => (x + y) % 3 == 0,
                        4 => (x / 3 + y / 2) % 2 == 0,
                        5 => x * y % 2 + x * y % 3 == 0,
                        6 => (x * y % 2 + x * y % 3) % 2 == 0,
                        _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
                    };
                    if (inv) mod[y, x] = !mod[y, x];
                }
        }

        int Penalty()
        {
            int p = 0;
            for (int pass = 0; pass < 2; pass++)
                for (int a = 0; a < size; a++)
                {
                    bool At(int i) => pass == 0 ? mod[a, i] : mod[i, a];
                    int run = 1;
                    for (int i = 1; i <= size; i++)
                    {
                        if (i < size && At(i) == At(i - 1)) run++;
                        else
                        {
                            if (run >= 5) p += 3 + (run - 5);
                            run = 1;
                        }
                    }
                    var sb = new StringBuilder(size);
                    for (int i = 0; i < size; i++) sb.Append(At(i) ? '1' : '0');
                    var s = sb.ToString();
                    foreach (var pat in new[] { "10111010000", "00001011101" })
                        for (int st = 0; ; )
                        {
                            int f = s.IndexOf(pat, st, StringComparison.Ordinal);
                            if (f < 0) break;
                            p += 40;
                            st = f + 1;
                        }
                }
            for (int y = 0; y < size - 1; y++)
                for (int x = 0; x < size - 1; x++)
                {
                    bool c = mod[y, x];
                    if (c == mod[y, x + 1] && c == mod[y + 1, x] && c == mod[y + 1, x + 1]) p += 3;
                }
            int dark = 0, total = size * size;
            foreach (var m in mod) if (m) dark++;
            int kk = 0;
            while (Math.Abs(dark * 20 - total * 10) > (kk + 1) * total) kk++;
            return p + kk * 10;
        }

        int best = 0, bestP = int.MaxValue;
        for (int m = 0; m < 8; m++)
        {
            ApplyMask(m);
            DrawFormat(m);
            int pp = Penalty();
            if (pp < bestP) { best = m; bestP = pp; }
            ApplyMask(m);
        }
        ApplyMask(best);
        DrawFormat(best);
        return mod;
    }

    /// <summary>The modules as a string of '1' and '0', row by row (for tests).</summary>
    public static string Bits(bool[,] m)
    {
        var sb = new StringBuilder(m.Length);
        for (int y = 0; y < m.GetLength(0); y++)
            for (int x = 0; x < m.GetLength(1); x++) sb.Append(m[y, x] ? '1' : '0');
        return sb.ToString();
    }
}
