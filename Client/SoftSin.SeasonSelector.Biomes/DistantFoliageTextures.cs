/* Distant foliage recipes and BC7 codec adapted from MrFums/SeasonsRestored, fea2982018ba7948902d6bb036ec1ab0e688cad8.
MIT License

Copyright (c) 2026 Fums

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
*/
using System;
using System.IO;
using System.Collections.Generic;
namespace SoftSin.SeasonSelector.Biomes;
internal static class DistantFoliageTextures
{
        internal sealed record Source(string File, long Offset, int Width, int Height, int Format, int Mips, int Length, ulong Check);
        internal sealed record Leaf(string Start, bool Orange, float[] Autumn, float[] Winter, float[] Summer, float[] Spring, float[] EarlySpring, float[] LateAutumn, float[] Left);
        internal sealed record Made(int Kind, string Name, bool Linear, int Slice, int Depth, int Width, int Height, int Format, int Mips, byte[] Data);

        private static readonly float[] Linear = MakeLinear();
        private static readonly byte[] Srgb = MakeSrgb();
        private static readonly float[] DryGrass = { Lin(0.60f), Lin(0.59f), Lin(0.58f) };
        private static readonly float[] DryBrush = { Lin(0.50f), Lin(0.48f), Lin(0.47f) };

        internal static Func<Made>? Tree(string data, string name, ESeason look)
        {
            if (look == ESeason.Autumn || !Sources.ContainsKey(name)) return null;
            var dry = name.StartsWith("grass_dry3_Impostor", StringComparison.Ordinal) ? DryGrass
                : name.StartsWith("brush_dry02_Impostor", StringComparison.Ordinal) ? DryBrush : null;
            if (dry != null)
            {
                return look != ESeason.Winter ? null : () => Frost(data, name, name, 3, 25, dry);
            }

            var leaf = Array.Find(Leaves, x => name.StartsWith(x.Start, StringComparison.Ordinal));
            if (leaf == null)
            {
                return null;
            }

            var (wanted, left) = look switch
            {
                ESeason.Winter => (leaf.Winter, 1f),
                ESeason.Spring => (leaf.Spring, leaf.Left[0]),
                ESeason.SpringEarly => (leaf.EarlySpring, leaf.Left[1]),
                ESeason.AutumnLate => (leaf.LateAutumn, leaf.Left[2]),
                _ => (leaf.Summer, 1f),
            };
            var grey = Luminance(leaf.Autumn[0], leaf.Autumn[1], leaf.Autumn[2]);
            float low = leaf.Orange ? 0.06f : 0.4f, high = leaf.Orange ? 0.2f : 0.6f;
            return () => Recode(data, name, name, 3, 25, (ref float r, ref float g, ref float b) =>
            {
                if (!leaf.Orange && look != ESeason.Winter)
                {
                    // green to green: keeps every shade
                    r *= wanted[0] / leaf.Autumn[0];
                    g *= wanted[1] / leaf.Autumn[1];
                    b *= wanted[2] / leaf.Autumn[2];
                    return;
                }

                // autumn's orange leaves have no blue at all, which tells them from the bark; the others are olive
                var t = Math.Clamp((b / MathF.Max(MathF.Max(r, g), MathF.Max(b, 1e-4f)) - low) / (high - low), 0f, 1f);
                var bark = t * t * (3 - 2 * t);
                var light = Luminance(r, g, b) / grey * (1 - bark);
                r = r * bark + light * wanted[0];
                g = g * bark + light * wanted[1];
                b = b * bark + light * wanted[2];
            }, left < 1 ? (r, g, b) => b < 0.2f * MathF.Max(r, g) : null, left);
        }

        // a dry plant (or swamp) keeps its shades and gets this mean colour
        private static Made Frost(string data, string from, string name, int kind, int format, float[] wanted)
        {
            var s = Sources[from];
            var top = Pixels(Read(data, s, 0, 1), s.Width, s.Height, s.Format);
            double sum = 0, n = 0;
            var solid = from.IndexOf("wamp", StringComparison.Ordinal) >= 0; // its alpha isn't cover
            for (var i = 0; i < top.Length; i += 4)
            {
                if (solid || top[i + 3] > 127)
                {
                    sum += Luminance(Linear[top[i]], Linear[top[i + 1]], Linear[top[i + 2]]);
                    n++;
                }
            }

            var mean = (float)(sum / Math.Max(n, 1));
            return Recode(data, from, name, kind, format, (ref float r, ref float g, ref float b) =>
            {
                var light = Math.Clamp(0.35f + 0.65f * Luminance(r, g, b) / mean, 0f, 1.7f);
                r = light * wanted[0];
                g = light * wanted[1];
                b = light * wanted[2];
            });
        }

        private delegate void Colour(ref float r, ref float g, ref float b);

        // every mip on its own: the game's have their own leaf cover
        // leaf: which pixels are leaves (as they come), left: how many of those stay, in clumps of a pixel or two
        // at every distance
        private static Made Recode(string data, string from, string name, int kind, int format, Colour change, Func<float, float, float, bool> leaf = null, float left = 1)
        {
            var s = Sources[from];
            var raw = Read(data, s, 0, s.Mips);
            var result = new byte[Size(s.Width, s.Height, s.Mips, format)];
            int w = s.Width, h = s.Height, at = 0, to = 0;
            for (var mip = 0; mip < s.Mips; mip++)
            {
                int inSize = Size(w, h, 1, s.Format), outSize = Size(w, h, 1, format);
                var px = Pixels(raw.AsSpan(at, inSize), w, h, s.Format);
                for (var i = 0; i < px.Length; i += 4)
                {
                    float r = Linear[px[i]], g = Linear[px[i + 1]], b = Linear[px[i + 2]];
                    if (leaf != null && px[i + 3] > 0 && leaf(r, g, b))
                    {
                        // clumps of 2 pixels in the sharpest picture, 1 in the others
                        int row = Math.Max(4, w), clump = Math.Max(1, 2 - mip), x = i / 4 % row / clump, y = i / 4 / row / clump;
                        var hash = unchecked((uint)(x * 374761393 + y * 668265263 + mip * 144665));
                        hash = unchecked((hash ^ hash >> 13) * 1274126177u);
                        if ((hash >> 8 & 1023) >= left * 1024)
                        {
                            px[i + 3] = 0;
                        }
                    }

                    change(ref r, ref g, ref b);
                    px[i] = ToSrgb(r);
                    px[i + 1] = ToSrgb(g);
                    px[i + 2] = ToSrgb(b);
                }

                Encode(px, Math.Max(4, w), Math.Max(4, h), format, result.AsSpan(to, outSize));
                at += inSize;
                to += outSize;
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
            }

            return new Made(kind, name, false, -1, 1, s.Width, s.Height, format, s.Mips, result);
        }

        private static byte[] Read(string data, Source s, long skip, int mips, int from = 0)
        {
            using var stream = new FileStream(Path.Combine(data, s.File), FileMode.Open, FileAccess.Read, FileShare.Read);
            var start = new byte[Math.Min(4096, s.Length)];
            stream.Seek(s.Offset, SeekOrigin.Begin);
            stream.ReadExactly(start);
            var hash = 0xcbf29ce484222325UL;
            foreach (var x in start)
            {
                hash = unchecked((hash ^ x) * 0x100000001b3UL);
            }

            if (hash != s.Check)
            {
                throw new InvalidDataException($"{s.File} isn't the file this version knows");
            }

            var bytes = new byte[Size(s.Width >> from, s.Height >> from, mips, s.Format)];
            stream.Seek(s.Offset + skip, SeekOrigin.Begin);
            stream.ReadExactly(bytes);
            return bytes;
        }

        private static int Size(int w, int h, int mips, int format)
        {
            var total = 0;
            for (var i = 0; i < mips; i++)
            {
                total += Math.Max(1, (w + 3) / 4) * Math.Max(1, (h + 3) / 4) * (format == 10 ? 8 : 16);
                w = Math.Max(1, w / 2);
                h = Math.Max(1, h / 2);
            }

            return total;
        }

        // RGBA bytes, whole blocks (so at least 4x4)
        internal static byte[] Pixels(ReadOnlySpan<byte> raw, int w, int h, int format)
        {
            w = Math.Max(4, w);
            h = Math.Max(4, h);
            var px = new byte[w * h * 4];
            Span<byte> block = stackalloc byte[64];
            var step = format == 10 ? 8 : 16;
            var at = 0;
            for (var y = 0; y < h; y += 4)
            {
                for (var x = 0; x < w; x += 4, at += step)
                {
                    if (format == 25)
                    {
                        DecodeBc7(raw.Slice(at, 16), block);
                    }
                    else
                    {
                        DecodeBc3(raw.Slice(at, step), block, format == 12);
                    }

                    for (var i = 0; i < 4; i++)
                    {
                        block.Slice(i * 16, 16).CopyTo(px.AsSpan(((y + i) * w + x) * 4, 16));
                    }
                }
            }

            return px;
        }

        private static void Encode(byte[] px, int w, int h, int format, Span<byte> to)
        {
            Span<byte> block = stackalloc byte[64];
            var at = 0;
            for (var y = 0; y < h; y += 4)
            {
                for (var x = 0; x < w; x += 4, at += 16)
                {
                    for (var i = 0; i < 4; i++)
                    {
                        px.AsSpan(((y + i) * w + x) * 4, 16).CopyTo(block.Slice(i * 16));
                    }

                    if (format == 25)
                    {
                        EncodeBc7(block, to.Slice(at, 16));
                    }
                    else
                    {
                        EncodeBc3(block, to.Slice(at, 16));
                    }
                }
            }
        }

        // DXT5 with its smaller sizes, each the average of the one before
        private static float Luminance(float r, float g, float b) => r * 0.2126f + g * 0.7152f + b * 0.0722f;
        private static float Lin(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
        private static byte ToSrgb(float c) => Srgb[(int)(Math.Clamp(c, 0f, 1f) * 16383 + 0.5f)];

        private static float[] MakeLinear()
        {
            var t = new float[256];
            for (var i = 0; i < 256; i++)
            {
                t[i] = Lin(i / 255f);
            }

            return t;
        }

        private static byte[] MakeSrgb()
        {
            var t = new byte[16384];
            for (var i = 0; i < t.Length; i++)
            {
                var c = i / 16383f;
                t[i] = (byte)((c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1 / 2.4f) - 0.055f) * 255 + 0.5f);
            }

            return t;
        }
        private static readonly Dictionary<string, Source> Sources = new(StringComparer.OrdinalIgnoreCase)
        {
            { "camomile01_Impostor Albedo", new Source("sharedassets25.assets.resS", 0L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "ash03_Impostor Albedo", new Source("sharedassets25.assets.resS", 353765696L, 1024, 1024, 25, 9, 1398096, 0xe14b6936c6be0d10UL) },
            { "ash_bush01_Impostor Albedo", new Source("sharedassets25.assets.resS", 355513312L, 512, 512, 25, 8, 349520, 0x67e6fe889f43b1a0UL) },
            { "filbert_dry02 Albedo", new Source("sharedassets25.assets.resS", 355862832L, 512, 512, 25, 8, 349520, 0xf63b70d5133b9e7dUL) },
            { "pine02_big Albedo", new Source("sharedassets25.assets.resS", 356212352L, 512, 1024, 25, 8, 699040, 0x30c44ddeec00c747UL) },
            { "oduvanchik01_Impostor Albedo", new Source("sharedassets25.assets.resS", 356911392L, 512, 512, 25, 8, 349520, 0xa2dc937a7179b21aUL) },
            { "pine04_big Albedo", new Source("sharedassets25.assets.resS", 357959952L, 512, 1024, 25, 8, 699040, 0xb5ff3337a1f4618cUL) },
            { "chamaenerion01_Impostor Albedo", new Source("sharedassets25.assets.resS", 358658992L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "filbert_small05 Albedo", new Source("sharedassets43.assets.resS", 0L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "fern01 Albedo", new Source("sharedassets17.assets.resS", 1048560L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "filbert_small03 Albedo", new Source("sharedassets17.assets.resS", 1747600L, 512, 512, 25, 8, 349520, 0x39af2d169a6cfcf1UL) },
            { "filbert_big03 Albedo", new Source("sharedassets17.assets.resS", 2446640L, 512, 512, 25, 8, 349520, 0x4a5bdd1e5ca752edUL) },
            { "tree02 Albedo", new Source("sharedassets17.assets.resS", 3495200L, 512, 512, 25, 8, 349520, 0x07fa1dc849faf865UL) },
            { "tree03 Albedo", new Source("sharedassets17.assets.resS", 3844720L, 512, 1024, 25, 8, 699040, 0xf6f6630bc08f1f86UL) },
            { "filbert_01_Impostor Albedo", new Source("sharedassets17.assets.resS", 5592320L, 512, 512, 25, 8, 349520, 0xde59726054695427UL) },
            { "plant_wolf02 Albedo", new Source("sharedassets17.assets.resS", 6990400L, 512, 512, 25, 8, 349520, 0xb67a3a0c171377b5UL) },
            { "birch03 Albedo", new Source("sharedassets17.assets.resS", 7339920L, 512, 512, 25, 8, 349520, 0xbd67c5d233cdcacbUL) },
            { "plant_wolf01 Albedo", new Source("sharedassets17.assets.resS", 7689440L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "birch02 Albedo", new Source("sharedassets17.assets.resS", 8738000L, 512, 512, 25, 8, 349520, 0x6860ba0f06285ac7UL) },
            { "brush_dry02_Impostor Albedo", new Source("sharedassets17.assets.resS", 63723536L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "grass_dry3_Impostor Albedo", new Source("sharedassets17.assets.resS", 65471136L, 512, 512, 25, 8, 349520, 0x4a414fb020f6d0a2UL) },
            { "filbert_small01 Albedo", new Source("sharedassets17.assets.resS", 66170176L, 512, 512, 25, 8, 349520, 0xfafa388aaba0ff76UL) },
            { "pine04 Albedo", new Source("sharedassets17.assets.resS", 66519696L, 512, 1024, 25, 8, 699040, 0x934c8411ae5e29a2UL) },
            { "tree01 Albedo", new Source("sharedassets17.assets.resS", 67568256L, 512, 512, 25, 8, 349520, 0xbaa30999ad338b9eUL) },
            { "filbert_dry03_Impostor Albedo", new Source("sharedassets17.assets.resS", 68267296L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "pine02 Albedo", new Source("sharedassets17.assets.resS", 68966336L, 512, 1024, 25, 8, 699040, 0xb148a5b621be5887UL) },
            { "birch01 Albedo", new Source("sharedassets17.assets.resS", 69665376L, 512, 1024, 25, 8, 699040, 0x73ca5266b681f0cdUL) },
            { "filbert_small02 Albedo", new Source("sharedassets17.assets.resS", 70713936L, 512, 512, 25, 8, 349520, 0x043600898fd12f5aUL) },
            { "fern02_Impostor Albedo", new Source("sharedassets17.assets.resS", 71412976L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "pine03 Albedo", new Source("sharedassets17.assets.resS", 71762496L, 512, 512, 25, 8, 349520, 0x1d3417d5c6816de7UL) },
            { "filbert_dry01 Albedo", new Source("sharedassets17.assets.resS", 72461536L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "pine01 Albedo", new Source("sharedassets5.assets.resS", 0L, 512, 512, 25, 8, 349520, 0xfa6e594a0876a06fUL) },
            { "pine05 Albedo", new Source("sharedassets5.assets.resS", 1195496048L, 512, 1024, 25, 8, 699040, 0xd350e98375dcb973UL) },
            { "filbert_big01 Albedo", new Source("sharedassets5.assets.resS", 1196544608L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "grass02 Albedo", new Source("sharedassets5.assets.resS", 1197593168L, 512, 512, 25, 8, 349520, 0xbb9c21201a1204deUL) },
            { "filbert_big02 Albedo", new Source("sharedassets5.assets.resS", 1197942688L, 512, 512, 25, 8, 349520, 0x86acf8cc438b48deUL) },
            { "ash02_Impostor Albedo", new Source("sharedassets19.assets.resS", 0L, 1024, 1024, 25, 9, 1398096, 0x41bb60b670d37894UL) },
            { "ash01_Impostor Albedo", new Source("sharedassets19.assets.resS", 58493488L, 1024, 1024, 25, 9, 1398096, 0xd31d87b5c8cb7effUL) },
            { "privet_hedge_Impostor Albedo", new Source("sharedassets221.assets.resS", 89349584L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "fibert_hedge_02_Impostor Albedo", new Source("sharedassets138.assets.resS", 0L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "pine_branch4_Impostor Albedo", new Source("sharedassets138.assets.resS", 699040L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "pine_branch1_Impostor Albedo", new Source("sharedassets138.assets.resS", 1048560L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "fibert_hedge_01_Impostor Albedo", new Source("sharedassets138.assets.resS", 16471584L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "privet_hedge_2_Impostor Albedo", new Source("sharedassets234.assets.resS", 73314272L, 512, 512, 25, 8, 349520, 0xa6f45416cb39c325UL) },
            { "filbert_medium01_Impostor Albedo", new Source("sharedassets193.assets.resS", 23025232L, 512, 512, 25, 8, 349520, 0x1fdd6468f4e6f78cUL) },
            { "filbert_small04_Impostor Albedo", new Source("sharedassets193.assets.resS", 23724272L, 512, 512, 25, 8, 349520, 0xde59726054695427UL) },
        };
        private static readonly Leaf[] Leaves =
        {
            new Leaf("birch", true, new[] { 0.1889f, 0.0406f, 0.0000f }, new[] { 0.2741f, 0.2612f, 0.2468f }, new[] { 0.0527f, 0.0904f, 0.0141f },
                new[] { 0.0901f, 0.1560f, 0.0460f }, new[] { 0.0329f, 0.0224f, 0.0118f }, new[] { 0.0461f, 0.0098f, 0.0000f }, new[] { 0.3f, 0.25f, 0.6f }),
            new Leaf("tree", true, new[] { 0.3913f, 0.0903f, 0.0000f }, new[] { 0.3454f, 0.3140f, 0.2664f }, new[] { 0.0968f, 0.1626f, 0.0377f },
                new[] { 0.0961f, 0.1504f, 0.0630f }, new[] { 0.1418f, 0.1118f, 0.0753f }, new[] { 0.0774f, 0.0171f, 0.0000f }, new[] { 0.75f, 0.5f, 0.65f }),
            new Leaf("filbert_dry", true, new[] { 0.3913f, 0.0903f, 0.0000f }, new[] { 0.3454f, 0.3140f, 0.2664f }, new[] { 0.1598f, 0.3419f, 0.0793f },
                new[] { 0.0961f, 0.1504f, 0.0630f }, new[] { 0.1418f, 0.1118f, 0.0753f }, new[] { 0.0774f, 0.0171f, 0.0000f }, new[] { 0.75f, 0.65f, 0.65f }),
            new Leaf("filbert", true, new[] { 0.3913f, 0.0903f, 0.0000f }, new[] { 0.3454f, 0.3140f, 0.2664f }, new[] { 0.0968f, 0.1626f, 0.0377f },
                new[] { 0.0961f, 0.1504f, 0.0630f }, new[] { 0.1418f, 0.1118f, 0.0753f }, new[] { 0.0774f, 0.0171f, 0.0000f }, new[] { 0.75f, 0.65f, 0.65f }),
            new Leaf("fibert", true, new[] { 0.3913f, 0.0903f, 0.0000f }, new[] { 0.3454f, 0.3140f, 0.2664f }, new[] { 0.0968f, 0.1626f, 0.0377f },
                new[] { 0.0961f, 0.1504f, 0.0630f }, new[] { 0.1418f, 0.1118f, 0.0753f }, new[] { 0.0774f, 0.0171f, 0.0000f }, new[] { 0.75f, 0.65f, 0.65f }),
            new Leaf("ash_bush", true, new[] { 0.2648f, 0.0564f, 0.0000f }, new[] { 0.3073f, 0.2932f, 0.2802f }, new[] { 0.0937f, 0.1599f, 0.0428f },
                new[] { 0.0898f, 0.1340f, 0.0548f }, new[] { 0.0623f, 0.0507f, 0.0393f }, new[] { 0.0741f, 0.0169f, 0.0000f }, new[] { 0.8f, 0.1f, 0.75f }),
            new Leaf("ash", true, new[] { 0.2941f, 0.0635f, 0.0000f }, new[] { 0.3032f, 0.2887f, 0.2761f }, new[] { 0.0931f, 0.1582f, 0.0435f },
                new[] { 0.0764f, 0.1133f, 0.0472f }, new[] { 0.0595f, 0.0476f, 0.0366f }, new[] { 0.0668f, 0.0159f, 0.0000f }, new[] { 0.4f, 0.05f, 0.35f }),
            new Leaf("fern", true, new[] { 0.3918f, 0.1029f, 0.0000f }, new[] { 0.8293f, 0.8168f, 0.8040f }, new[] { 0.0490f, 0.0968f, 0.0150f },
                new[] { 0.0648f, 0.1725f, 0.0234f }, new[] { 0.1287f, 0.0937f, 0.0576f }, new[] { 0.1231f, 0.0244f, 0.0000f }, new[] { 0.95f, 1f, 0.75f }),
            new Leaf("plant_wolf", true, new[] { 0.1764f, 0.0422f, 0.0000f }, new[] { 0.3027f, 0.2601f, 0.2252f }, new[] { 0.1026f, 0.1398f, 0.0608f },
                new[] { 0.0518f, 0.1951f, 0.0389f }, new[] { 0.1018f, 0.0722f, 0.0477f }, new[] { 0.0628f, 0.0156f, 0.0000f }, new[] { 1f, 1f, 1f }),
            new Leaf("camomile", true, new[] { 0.1400f, 0.0472f, 0.0000f }, new[] { 0.2207f, 0.1915f, 0.1353f }, new[] { 0.1109f, 0.1894f, 0.0702f },
                new[] { 0.0898f, 0.1234f, 0.0443f }, new[] { 0.0960f, 0.1254f, 0.0418f }, new[] { 0.0695f, 0.0206f, 0.0000f }, new[] { 1f, 1f, 1f }),
            new Leaf("privet_hedge_2", true, new[] { 0.1627f, 0.0265f, 0.0000f }, new[] { 0.2214f, 0.2047f, 0.1958f }, new[] { 0.0595f, 0.0922f, 0.0134f },
                new[] { 0.1654f, 0.3187f, 0.0248f }, new[] { 0.0682f, 0.0559f, 0.0243f }, new[] { 0.0720f, 0.0147f, 0.0001f }, new[] { 1f, 1f, 1f }),
            new Leaf("privet_hedge", true, new[] { 0.1973f, 0.0317f, 0.0000f }, new[] { 0.2440f, 0.2281f, 0.2136f }, new[] { 0.0584f, 0.0908f, 0.0132f },
                new[] { 0.1633f, 0.3170f, 0.0247f }, new[] { 0.0767f, 0.0710f, 0.0249f }, new[] { 0.1291f, 0.0224f, 0.0000f }, new[] { 1f, 1f, 1f }),
            new Leaf("pine", false, new[] { 0.1460f, 0.1559f, 0.0460f }, new[] { 0.5111f, 0.5193f, 0.4659f }, new[] { 0.0848f, 0.1671f, 0.0249f },
                new[] { 0.1205f, 0.1646f, 0.0483f }, new[] { 0.1065f, 0.1137f, 0.0336f }, new[] { 0.1460f, 0.1559f, 0.0460f }, new[] { 1f, 1f, 1f }),
            new Leaf("oduvanchik", false, new[] { 0.1333f, 0.1299f, 0.0682f }, new[] { 0.2166f, 0.2098f, 0.1762f }, new[] { 0.0464f, 0.0693f, 0.0161f },
                new[] { 0.0818f, 0.0909f, 0.0387f }, new[] { 0.1250f, 0.1211f, 0.1017f }, new[] { 0.1333f, 0.1299f, 0.0682f }, new[] { 1f, 1f, 1f }),
            new Leaf("chamaenerion", false, new[] { 0.0886f, 0.0829f, 0.0375f }, new[] { 0.4891f, 0.4610f, 0.4276f }, new[] { 0.1181f, 0.1639f, 0.0612f },
                new[] { 0.0644f, 0.0918f, 0.0318f }, new[] { 0.2822f, 0.2660f, 0.2467f }, new[] { 0.1576f, 0.1062f, 0.0831f }, new[] { 1f, 1f, 1f }),
            new Leaf("grass02", false, new[] { 0.1239f, 0.0855f, 0.0436f }, new[] { 0.3618f, 0.3192f, 0.2712f }, new[] { 0.0640f, 0.1025f, 0.0163f },
                new[] { 0.1227f, 0.2883f, 0.0550f }, new[] { 0.0904f, 0.0624f, 0.0318f }, new[] { 0.0872f, 0.0562f, 0.0277f }, new[] { 1f, 1f, 1f }),
        };

        private static readonly ushort[] P2 = { 0xcccc, 0x8888, 0xeeee, 0xecc8, 0xc880, 0xfeec, 0xfec8, 0xec80, 0xc800, 0xffec, 0xfe80, 0xe800, 0xffe8, 0xff00, 0xfff0, 0xf000, 0xf710, 0x008e, 0x7100, 0x08ce, 0x008c, 0x7310, 0x3100, 0x8cce, 0x088c, 0x3110, 0x6666, 0x366c, 0x17e8, 0x0ff0, 0x718e, 0x399c, 0xaaaa, 0xf0f0, 0x5a5a, 0x33cc, 0x3c3c, 0x55aa, 0x9696, 0xa55a, 0x73ce, 0x13c8, 0x324c, 0x3bdc, 0x6996, 0xc33c, 0x9966, 0x0660, 0x0272, 0x04e4, 0x4e40, 0x2720, 0xc936, 0x936c, 0x39c6, 0x639c, 0x9336, 0x9cc6, 0x817e, 0xe718, 0xccf0, 0x0fcc, 0x7744, 0xee22 };
        private static readonly uint[] P3 = { 0xaa685050u, 0x6a5a5040u, 0x5a5a4200u, 0x5450a0a8u, 0xa5a50000u, 0xa0a05050u, 0x5555a0a0u, 0x5a5a5050u, 0xaa550000u, 0xaa555500u, 0xaaaa5500u, 0x90909090u, 0x94949494u, 0xa4a4a4a4u, 0xa9a59450u, 0x2a0a4250u, 0xa5945040u, 0x0a425054u, 0xa5a5a500u, 0x55a0a0a0u, 0xa8a85454u, 0x6a6a4040u, 0xa4a45000u, 0x1a1a0500u, 0x0050a4a4u, 0xaaa59090u, 0x14696914u, 0x69691400u, 0xa08585a0u, 0xaa821414u, 0x50a4a450u, 0x6a5a0200u, 0xa9a58000u, 0x5090a0a8u, 0xa8a09050u, 0x24242424u, 0x00aa5500u, 0x24924924u, 0x24499224u, 0x50a50a50u, 0x500aa550u, 0xaaaa4444u, 0x66660000u, 0xa5a0a5a0u, 0x50a050a0u, 0x69286928u, 0x44aaaa44u, 0x66666600u, 0xaa444444u, 0x54a854a8u, 0x95809580u, 0x96969600u, 0xa85454a8u, 0x80959580u, 0xaa141414u, 0x96960000u, 0xaaaa1414u, 0xa05050a0u, 0xa0a5a5a0u, 0x96000000u, 0x40804080u, 0xa9a8a9a8u, 0xaaaaaa44u, 0x2a4a5254u };
        private static readonly byte[] A2 = { 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2, 15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6, 6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15 };
        private static readonly byte[] A3a = { 3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3, 3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15, 8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15, 3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3 };
        private static readonly byte[] A3b = { 15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8, 15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8, 15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8, 15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8 };
        private static readonly int[] W2 = { 0, 21, 43, 64 };
        private static readonly int[] W3 = { 0, 9, 18, 27, 37, 46, 55, 64 };
        private static readonly int[] W4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };

        // ---- reading

        private static void DecodeBc3(ReadOnlySpan<byte> b, Span<byte> px, bool alpha)
        {
            if (alpha)
            {
                Span<int> a = stackalloc int[8];
                a[0] = b[0];
                a[1] = b[1];
                for (var i = 2; i < 8; i++)
                {
                    a[i] = a[0] > a[1] ? ((8 - i) * a[0] + (i - 1) * a[1]) / 7 : i < 6 ? ((6 - i) * a[0] + (i - 1) * a[1]) / 5 : i == 6 ? 0 : 255;
                }

                ulong bits = 0;
                for (var i = 0; i < 6; i++)
                {
                    bits |= (ulong)b[2 + i] << (8 * i);
                }

                for (var i = 0; i < 16; i++, bits >>= 3)
                {
                    px[i * 4 + 3] = (byte)a[(int)(bits & 7)];
                }

                b = b.Slice(8);
            }

            int c0 = b[0] | b[1] << 8, c1 = b[2] | b[3] << 8;
            Span<int> pal = stackalloc int[12];
            From565(c0, pal);
            From565(c1, pal.Slice(3));
            for (var c = 0; c < 3; c++)
            {
                var four = alpha || c0 > c1;
                pal[6 + c] = four ? (2 * pal[c] + pal[3 + c]) / 3 : (pal[c] + pal[3 + c]) / 2;
                pal[9 + c] = four ? (pal[c] + 2 * pal[3 + c]) / 3 : 0;
            }

            for (var i = 0; i < 16; i++)
            {
                var k = (b[4 + (i >> 2)] >> (2 * (i & 3)) & 3) * 3;
                px[i * 4] = (byte)pal[k];
                px[i * 4 + 1] = (byte)pal[k + 1];
                px[i * 4 + 2] = (byte)pal[k + 2];
                if (!alpha)
                {
                    px[i * 4 + 3] = 255;
                }
            }
        }

        private static void From565(int c, Span<int> to)
        {
            int r = c >> 11, g = c >> 5 & 63, b = c & 31;
            to[0] = r << 3 | r >> 2;
            to[1] = g << 2 | g >> 4;
            to[2] = b << 3 | b >> 2;
        }

        private ref struct Bits
        {
            private ulong _low, _high;

            internal Bits(ReadOnlySpan<byte> b)
            {
                _low = BitConverter.ToUInt64(b);
                _high = BitConverter.ToUInt64(b.Slice(8));
            }

            internal int Take(int n)
            {
                if (n == 0)
                {
                    return 0;
                }

                var v = (int)(_low & ((1UL << n) - 1));
                _low = _low >> n | _high << (64 - n);
                _high >>= n;
                return v;
            }
        }

        // mode -> subsets, partition bits, rotation bits, index mode bits, colour bits, alpha bits, p-bits (1 per endpoint,
        // 2 per subset), index bits, second index bits
        private static readonly byte[,] Modes =
        {
            { 3, 4, 0, 0, 4, 0, 1, 3, 0 }, { 2, 6, 0, 0, 6, 0, 2, 3, 0 }, { 3, 6, 0, 0, 5, 0, 0, 2, 0 }, { 2, 6, 0, 0, 7, 0, 1, 2, 0 },
            { 1, 0, 2, 1, 5, 6, 0, 2, 3 }, { 1, 0, 2, 0, 7, 8, 0, 2, 2 }, { 1, 0, 0, 0, 7, 7, 1, 4, 0 }, { 2, 6, 0, 0, 5, 5, 1, 2, 0 },
        };

        private static void DecodeBc7(ReadOnlySpan<byte> b, Span<byte> px)
        {
            var mode = b[0] == 0 ? 8 : System.Numerics.BitOperations.TrailingZeroCount((uint)b[0]);
            if (mode > 7)
            {
                px.Slice(0, 64).Clear();
                return;
            }

            var bits = new Bits(b);
            bits.Take(mode + 1);
            int subsets = Modes[mode, 0], cb = Modes[mode, 4], ab = Modes[mode, 5], pk = Modes[mode, 6], ib = Modes[mode, 7], ib2 = Modes[mode, 8];
            int part = bits.Take(Modes[mode, 1]), rotation = bits.Take(Modes[mode, 2]), swap = bits.Take(Modes[mode, 3]);
            Span<int> e = stackalloc int[24];
            for (var c = 0; c < 3; c++)
            {
                for (var i = 0; i < subsets * 2; i++)
                {
                    e[i * 4 + c] = bits.Take(cb);
                }
            }

            for (var i = 0; i < subsets * 2; i++)
            {
                e[i * 4 + 3] = ab > 0 ? bits.Take(ab) : 255;
            }

            if (pk > 0)
            {
                Span<int> p = stackalloc int[6];
                for (var i = 0; i < (pk == 1 ? subsets * 2 : subsets); i++)
                {
                    p[i] = bits.Take(1);
                }

                for (var i = 0; i < subsets * 2; i++)
                {
                    for (var c = 0; c < (ab > 0 ? 4 : 3); c++)
                    {
                        e[i * 4 + c] = e[i * 4 + c] << 1 | p[pk == 1 ? i : i >> 1];
                    }
                }

                cb++;
                ab = ab > 0 ? ab + 1 : 0;
            }

            for (var i = 0; i < subsets * 2; i++)
            {
                for (var c = 0; c < (ab > 0 ? 4 : 3); c++)
                {
                    var n = c < 3 ? cb : ab;
                    var v = e[i * 4 + c] << (8 - n);
                    e[i * 4 + c] = v | v >> n;
                }
            }

            Span<int> first = stackalloc int[16], second = stackalloc int[16], set = stackalloc int[16];
            for (var i = 0; i < 16; i++)
            {
                set[i] = subsets == 1 ? 0 : subsets == 2 ? P2[part] >> i & 1 : (int)(P3[part] >> (2 * i) & 3);
                var anchor = i == 0 || (subsets == 2 && i == A2[part]) || (subsets == 3 && (i == A3a[part] || i == A3b[part]));
                first[i] = bits.Take(anchor ? ib - 1 : ib);
            }

            for (var i = 0; i < 16 && ib2 > 0; i++)
            {
                second[i] = bits.Take(i == 0 ? ib2 - 1 : ib2);
            }

            for (var i = 0; i < 16; i++)
            {
                int wc = Weight(first[i], ib), wa = ib2 > 0 ? Weight(second[i], ib2) : wc;
                if (swap == 1)
                {
                    (wc, wa) = (wa, wc);
                }

                var k = set[i] * 8;
                for (var c = 0; c < 4; c++)
                {
                    var w = c < 3 ? wc : wa;
                    px[i * 4 + c] = (byte)((e[k + c] * (64 - w) + e[k + 4 + c] * w + 32) >> 6);
                }

                if (rotation > 0)
                {
                    (px[i * 4 + 3], px[i * 4 + rotation - 1]) = (px[i * 4 + rotation - 1], px[i * 4 + 3]);
                }
            }
        }

        private static int Weight(int index, int bits) => bits == 2 ? W2[index] : bits == 3 ? W3[index] : W4[index];

        // ---- writing: endpoints along the block's main colour axis, then moved once to where its pixels want them

        // the main axis of n channels of the 16 pixels, and the two ends on it
        private static void Ends(ReadOnlySpan<byte> px, int n, Span<float> a, Span<float> b)
        {
            Span<float> mean = stackalloc float[4], cov = stackalloc float[16], axis = stackalloc float[4], next = stackalloc float[4];
            mean.Clear();
            cov.Clear();
            for (var i = 0; i < 16; i++)
            {
                for (var c = 0; c < n; c++)
                {
                    mean[c] += px[i * 4 + c] / 16f;
                }
            }

            for (var i = 0; i < 16; i++)
            {
                for (var c = 0; c < n; c++)
                {
                    for (var d = c; d < n; d++)
                    {
                        cov[c * 4 + d] += (px[i * 4 + c] - mean[c]) * (px[i * 4 + d] - mean[d]);
                    }
                }
            }

            var top = 0;
            for (var c = 0; c < n; c++)
            {
                for (var d = 0; d < c; d++)
                {
                    cov[c * 4 + d] = cov[d * 4 + c];
                }

                if (cov[c * 5] > cov[top * 5])
                {
                    top = c;
                }
            }

            for (var c = 0; c < n; c++)
            {
                axis[c] = cov[top * 4 + c];
            }

            for (var step = 0; step < 5; step++)
            {
                var length = 0f;
                for (var c = 0; c < n; c++)
                {
                    next[c] = 0;
                    for (var d = 0; d < n; d++)
                    {
                        next[c] += cov[c * 4 + d] * axis[d];
                    }

                    length += next[c] * next[c];
                }

                length = length > 1e-12f ? 1f / MathF.Sqrt(length) : 0f;
                for (var c = 0; c < n; c++)
                {
                    axis[c] = next[c] * length;
                }
            }

            float low = 0, high = 0;
            for (var i = 0; i < 16; i++)
            {
                var t = 0f;
                for (var c = 0; c < n; c++)
                {
                    t += (px[i * 4 + c] - mean[c]) * axis[c];
                }

                low = MathF.Min(low, t);
                high = MathF.Max(high, t);
            }

            for (var c = 0; c < n; c++)
            {
                a[c] = Math.Clamp(mean[c] + axis[c] * low, 0f, 255f);
                b[c] = Math.Clamp(mean[c] + axis[c] * high, 0f, 255f);
            }
        }

        // least squares: the ends that suit the chosen weights (0..1 from a to b) best
        private static void Refit(ReadOnlySpan<byte> px, int n, ReadOnlySpan<float> w, Span<float> a, Span<float> b)
        {
            float aa = 0, ab = 0, bb = 0;
            Span<float> xa = stackalloc float[4], xb = stackalloc float[4];
            xa.Clear();
            xb.Clear();
            for (var i = 0; i < 16; i++)
            {
                float t = w[i], s = 1 - t;
                aa += s * s;
                ab += s * t;
                bb += t * t;
                for (var c = 0; c < n; c++)
                {
                    xa[c] += s * px[i * 4 + c];
                    xb[c] += t * px[i * 4 + c];
                }
            }

            var det = aa * bb - ab * ab;
            if (det < 1e-4f)
            {
                return;
            }

            for (var c = 0; c < n; c++)
            {
                a[c] = Math.Clamp((xa[c] * bb - xb[c] * ab) / det, 0f, 255f);
                b[c] = Math.Clamp((xb[c] * aa - xa[c] * ab) / det, 0f, 255f);
            }
        }

        // the nearest of the levels between two ends for each pixel; returns the squared error
        private static int Pick(ReadOnlySpan<byte> px, int from, int n, ReadOnlySpan<int> a, ReadOnlySpan<int> b, int[] weights, Span<int> index)
        {
            Span<int> pal = stackalloc int[64];
            var count = weights.Length;
            for (var k = 0; k < count; k++)
            {
                for (var c = 0; c < n; c++)
                {
                    pal[k * 4 + c] = (a[c] * (64 - weights[k]) + b[c] * weights[k] + 32) >> 6;
                }
            }

            var axis = 0;
            for (var c = 0; c < n; c++)
            {
                axis += (b[c] - a[c]) * (b[c] - a[c]);
            }

            var scale = axis > 0 ? (count - 1f) / axis : 0f;
            var total = 0;
            for (var i = 0; i < 16; i++)
            {
                var dot = 0;
                for (var c = 0; c < n; c++)
                {
                    dot += (px[i * 4 + from + c] - a[c]) * (b[c] - a[c]);
                }

                var at = Math.Clamp((int)(dot * scale + 0.5f), 0, count - 1);
                var best = int.MaxValue;
                for (var k = Math.Max(0, at - 1); k <= Math.Min(count - 1, at + 1); k++)
                {
                    var error = 0;
                    for (var c = 0; c < n; c++)
                    {
                        var d = px[i * 4 + from + c] - pal[k * 4 + c];
                        error += d * d;
                    }

                    if (error < best)
                    {
                        best = error;
                        index[i] = k;
                    }
                }

                total += best;
            }

            return total;
        }

        private static readonly int[] Dxt = { 0, 21, 43, 64 };  // thirds

        private static void EncodeBc3(ReadOnlySpan<byte> px, Span<byte> to)
        {
            int a0 = 0, a1 = 255;
            for (var i = 0; i < 16; i++)
            {
                a0 = Math.Max(a0, px[i * 4 + 3]);
                a1 = Math.Min(a1, px[i * 4 + 3]);
            }

            to[0] = (byte)a0;
            to[1] = (byte)a1;
            ulong bits = 0;
            for (var i = 0; i < 16 && a0 > a1; i++)
            {
                var k = ((a0 - px[i * 4 + 3]) * 14 + (a0 - a1)) / (2 * (a0 - a1)); // 0..7 from a0 to a1
                bits |= (ulong)(k == 0 ? 0 : k == 7 ? 1 : k + 1) << (3 * i);
            }

            for (var i = 0; i < 6; i++)
            {
                to[2 + i] = (byte)(bits >> (8 * i));
            }

            Span<float> a = stackalloc float[4], b = stackalloc float[4], w = stackalloc float[16];
            Span<int> ia = stackalloc int[3], ib = stackalloc int[3], index = stackalloc int[16], kept = stackalloc int[16];
            Ends(px, 3, a, b);
            int best = int.MaxValue, c0 = 0, c1 = 0;
            for (var pass = 0; pass < 2; pass++)
            {
                int p = To565(a), q = To565(b);
                From565(p, ia);
                From565(q, ib);
                var error = Pick(px, 0, 3, ia, ib, Dxt, index);
                if (error < best)
                {
                    best = error;
                    c0 = p;
                    c1 = q;
                    index.CopyTo(kept);
                }

                if (pass == 0)
                {
                    for (var i = 0; i < 16; i++)
                    {
                        w[i] = index[i] / 3f;
                    }

                    Refit(px, 3, w, a, b);
                }
            }

            // some readers take c0 <= c1 for DXT1's other palette
            var flip = c0 < c1;
            uint colours = 0;
            for (var i = 0; i < 16 && c0 != c1; i++)
            {
                var k = flip ? 3 - kept[i] : kept[i];
                colours |= (uint)(k == 0 ? 0 : k == 3 ? 1 : k + 1) << (2 * i);
            }

            if (flip)
            {
                (c0, c1) = (c1, c0);
            }

            to[8] = (byte)c0;
            to[9] = (byte)(c0 >> 8);
            to[10] = (byte)c1;
            to[11] = (byte)(c1 >> 8);
            BitConverter.TryWriteBytes(to.Slice(12), colours);
        }

        private static int To565(ReadOnlySpan<float> c)
        {
            return (int)(c[0] * 31 / 255 + 0.5f) << 11 | (int)(c[1] * 63 / 255 + 0.5f) << 5 | (int)(c[2] * 31 / 255 + 0.5f);
        }

        private ref struct Writer
        {
            private ulong _low, _high;
            private int _at;

            internal void Put(int v, int n)
            {
                if (_at < 64)
                {
                    _low |= (ulong)(uint)v << _at;
                    if (_at + n > 64)
                    {
                        _high |= (ulong)(uint)v >> (64 - _at);
                    }
                }
                else
                {
                    _high |= (ulong)(uint)v << (_at - 64);
                }

                _at += n;
            }

            internal void Save(Span<byte> to)
            {
                BitConverter.TryWriteBytes(to, _low);
                BitConverter.TryWriteBytes(to.Slice(8), _high);
            }
        }

        // BC7 with its two one-colour-line modes: 6 (colour and alpha together, 16 levels) and 5 (apart, 4 levels each)
        private static void EncodeBc7(ReadOnlySpan<byte> px, Span<byte> to)
        {
            Span<float> a = stackalloc float[4], b = stackalloc float[4], w = stackalloc float[16];
            Span<int> ia = stackalloc int[4], ib = stackalloc int[4], qa = stackalloc int[4], qb = stackalloc int[4], index = stackalloc int[16];
            Span<int> ka = stackalloc int[4], kb = stackalloc int[4], kept = stackalloc int[16];
            int best = int.MaxValue, pa = 0, pb = 0;
            Ends(px, 4, a, b);
            for (var pass = 0; pass < 2; pass++)
            {
                var p = Quantise(a, qa, ia);
                var q = Quantise(b, qb, ib);
                var error = Pick(px, 0, 4, ia, ib, W4, index);
                if (error < best)
                {
                    best = error;
                    pa = p;
                    pb = q;
                    qa.CopyTo(ka);
                    qb.CopyTo(kb);
                    index.CopyTo(kept);
                }

                if (pass == 0)
                {
                    for (var i = 0; i < 16; i++)
                    {
                        w[i] = W4[index[i]] / 64f;
                    }

                    Refit(px, 4, w, a, b);
                }
            }

            var writer = new Writer();
            if (best > 16 * 12)
            {
                // alpha goes its own way in this block (a leaf's edge)?
                Span<int> alpha = stackalloc int[16], colour = stackalloc int[16], ca = stackalloc int[3], cb = stackalloc int[3];
                Span<int> aa = stackalloc int[1], ab = stackalloc int[1];
                aa[0] = 255;
                for (var i = 0; i < 16; i++)
                {
                    aa[0] = Math.Min(aa[0], px[i * 4 + 3]);
                    ab[0] = Math.Max(ab[0], px[i * 4 + 3]);
                }

                var other = Pick(px, 3, 1, aa, ab, W2, alpha);
                Ends(px, 3, a, b);
                var lowest = int.MaxValue;
                for (var pass = 0; pass < 2 && other < best; pass++)
                {
                    for (var c = 0; c < 3; c++)
                    {
                        qa[c] = (int)(a[c] * 127 / 255 + 0.5f);
                        qb[c] = (int)(b[c] * 127 / 255 + 0.5f);
                        ia[c] = qa[c] << 1 | qa[c] >> 6;
                        ib[c] = qb[c] << 1 | qb[c] >> 6;
                    }

                    var error = Pick(px, 0, 3, ia, ib, W2, index);
                    if (error < lowest)
                    {
                        lowest = error;
                        qa.Slice(0, 3).CopyTo(ca);
                        qb.Slice(0, 3).CopyTo(cb);
                        index.CopyTo(colour);
                    }

                    if (pass == 0)
                    {
                        for (var i = 0; i < 16; i++)
                        {
                            w[i] = W2[index[i]] / 64f;
                        }

                        Refit(px, 3, w, a, b);
                    }
                }

                if (lowest != int.MaxValue && lowest + other < best)
                {
                    // the first pixel's index has its top bit left out: swap the ends when it is set
                    if (colour[0] > 1)
                    {
                        for (var c = 0; c < 3; c++)
                        {
                            (ca[c], cb[c]) = (cb[c], ca[c]);
                        }

                        Flip(colour, 3);
                    }

                    if (alpha[0] > 1)
                    {
                        (aa[0], ab[0]) = (ab[0], aa[0]);
                        Flip(alpha, 3);
                    }

                    writer.Put(1 << 5, 6);
                    writer.Put(0, 2);
                    for (var c = 0; c < 3; c++)
                    {
                        writer.Put(ca[c], 7);
                        writer.Put(cb[c], 7);
                    }

                    writer.Put(aa[0], 8);
                    writer.Put(ab[0], 8);
                    for (var i = 0; i < 16; i++)
                    {
                        writer.Put(colour[i], i == 0 ? 1 : 2);
                    }

                    for (var i = 0; i < 16; i++)
                    {
                        writer.Put(alpha[i], i == 0 ? 1 : 2);
                    }

                    writer.Save(to);
                    return;
                }
            }

            if (kept[0] > 7)
            {
                for (var c = 0; c < 4; c++)
                {
                    (ka[c], kb[c]) = (kb[c], ka[c]);
                }

                (pa, pb) = (pb, pa);
                Flip(kept, 15);
            }

            writer.Put(1 << 6, 7);
            for (var c = 0; c < 4; c++)
            {
                writer.Put(ka[c], 7);
                writer.Put(kb[c], 7);
            }

            writer.Put(pa, 1);
            writer.Put(pb, 1);
            for (var i = 0; i < 16; i++)
            {
                writer.Put(kept[i], i == 0 ? 3 : 4);
            }

            writer.Save(to);
        }

        private static void Flip(Span<int> index, int top)
        {
            for (var i = 0; i < 16; i++)
            {
                index[i] = top - index[i];
            }
        }

        // 7 bits a channel and one shared lowest bit: the better of the two
        private static int Quantise(ReadOnlySpan<float> v, Span<int> q, Span<int> full)
        {
            float least = float.MaxValue;
            var p = 0;
            for (var bit = 0; bit < 2; bit++)
            {
                var error = 0f;
                for (var c = 0; c < 4; c++)
                {
                    var x = Math.Clamp((int)((v[c] - bit) / 2 + 0.5f), 0, 127) * 2 + bit;
                    error += (x - v[c]) * (x - v[c]);
                }

                // fully clear and fully solid pixels must stay so
                if (error < least)
                {
                    least = error;
                    p = bit;
                }
            }

            for (var c = 0; c < 4; c++)
            {
                q[c] = Math.Clamp((int)((v[c] - p) / 2 + 0.5f), 0, 127);
                full[c] = q[c] << 1 | p;
            }

            return p;
        }

}
