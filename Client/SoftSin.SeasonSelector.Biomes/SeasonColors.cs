/* Color rules adapted from MrFums/SeasonsRestored, fea2982.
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
using System.Collections.Generic;
using UnityEngine;

namespace SoftSin.SeasonSelector.Biomes
{
    // The colour a leaf material multiplies its picture with. 1.3.5 bakes one autumn orange (1, 0.616, 0) into every
    // leaf material: it takes all blue out, so even a snowy or a green picture comes out orange. 4.1 changed it with the
    // season: white in winter, a light grey on every tree and plant in both springs, a darker orange in late autumn, and in
    // summer the values below (all read from 4.1's own materials).
    internal static class SeasonColors
    {
        // summer, "texture without season|material", then "texture" alone; an orange one not listed gets white
        private static readonly Dictionary<string, Color> Summer = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase)
        {
            { "fern01_atlas", C(0.516f, 0.662f, 0.535f) },
            { "tree01_atlas|Leaves_0_leaf", C(0.801f, 0.719f, 0.719f) },
            { "tree01_atlas|Leaves_1", C(0.801f, 0.719f, 0.719f) },
            { "tree01_atlas|Leaves_2", C(0.801f, 0.719f, 0.719f) },
            { "plant_wolf01_atlas", C(0.919f, 0.919f, 0.919f) },
            { "salvia01_atlas", C(0.853f, 0.853f, 0.853f) },
            { "grass01_atlas", C(0.75f, 0.711f, 0.711f) },
            { "grass03_atlas", C(0.941f, 0.837f, 0.837f) },
            { "grass_last_d|Leaves_2", C(0.813f, 0.853f, 0.79f) },
            { "camomile01_atlas|camomile01", C(0.816f, 0.816f, 0.816f) },
            { "camomile01_atlas|camomile01_lod", C(0.926f, 0.926f, 0.926f) },
            { "chamaenerion01_atlas|chamaenerion", C(1f, 1f, 1f) },
            { "chamaenerion01_atlas|chamaenerion_lod", C(0.559f, 0.559f, 0.559f) },
            { "oduvanchik01_atlas", C(0.735f, 0.735f, 0.735f) },
            { "pine01_atlas", C(0.845f, 1f, 0.816f) },
        };

        private static readonly HashSet<string> Barks = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "americanhollybark", "greenashbark", "chamaenerion01_atlas", "camomile01_atlas", "grass_last_d",
        };

        // The colour for a leaf material whose picture was just changed; false: leave the one it has.
        internal static bool Leaves(ESeason look, string texture, string material, Color now, out Color wanted)
        {
            wanted = Color.white;
            var orange = IsAutumn(now);
            if (look is ESeason.Spring && !texture.StartsWith("privet_hedge", StringComparison.OrdinalIgnoreCase)
                && (orange || Summer.ContainsKey(texture) || Barks.Contains(texture)))
            {
                wanted = C(0.784f, 0.784f, 0.784f);
            }
            else if (look == ESeason.AutumnLate)
            {
                if (!orange)
                {
                    return false;
                }

                wanted = texture.StartsWith("privet_hedge_2", StringComparison.OrdinalIgnoreCase) ? C(0.745f, 0.548f, 0.12f)
                    : texture.StartsWith("privet_hedge", StringComparison.OrdinalIgnoreCase) ? C(0.896f, 0.635f, 0.059f)
                    : C(0.631f, 0.388f, 0f);
            }
            else if (look == ESeason.Summer)
            {
                // an instance is called "Leaves_1 (Instance)"
                var name = (material ?? "").Replace(" (Instance)", "");
                if (!Summer.TryGetValue(texture + "|" + name, out wanted) && !Summer.TryGetValue(texture, out wanted))
                {
                    wanted = Color.white;
                    if (!orange)
                    {
                        return false;
                    }
                }
            }
            else if (!orange)
            {
                return false;
            }

            wanted.a = now.a; // some of these shaders use it for something else
            return true;
        }

        // healthy and dry colour of each grass in 4.1's summer
        private static readonly Dictionary<string, (Color Healthy, Color Dry)> SummerColors = new Dictionary<string, (Color, Color)>
        {
            { "field_grass_d", (C(1f, 1f, 1f), C(0.858f, 1f, 0.743f)) },
            { "grass2_d", (C(1f, 1f, 1f), C(1f, 0.975f, 0.735f)) },
            { "grass3_d", (C(0.931f, 1f, 0.184f), C(0.896f, 0.771f, 0.047f)) },
            { "grass4_d", (C(0.986f, 0.993f, 0.956f), C(0.582f, 0.647f, 0.509f)) },
            { "grass5_d", (C(1f, 1f, 1f), C(1f, 0.935f, 0.794f)) },
            { "grass5_512_d", (C(1f, 1f, 1f), C(1f, 0.983f, 0.824f)) },
            { "grass6_d", (C(1f, 1f, 1f), C(1f, 0.98f, 0.787f)) },
            { "grass6_d_02", (C(1f, 1f, 1f), C(1f, 0.98f, 0.787f)) },
            { "grass_02_512_d", (C(0.699f, 0.824f, 0.533f), C(1f, 1f, 1f)) },
            { "grass_02_d", (C(0.699f, 0.824f, 0.533f), C(1f, 1f, 1f)) },
            { "grass_2_roma", (C(0.522f, 0.407f, 0.303f), C(0.788f, 0.816f, 0.66f)) },
            { "grass_new_1_d", (C(1f, 1f, 1f), C(0.573f, 0.625f, 0.524f)) },
            { "grass_new_2_d", (C(0.868f, 0.83f, 0.708f), C(0.62f, 0.654f, 0.524f)) },
            { "grass_new_3_d", (C(0.916f, 1f, 0.868f), C(0.962f, 1f, 0.89f)) },
            { "t_krapivalittle_a", (C(0.385f, 0.449f, 0.369f), C(0.779f, 0.824f, 0.654f)) },
            { "t_whitgrass_a", (C(0.779f, 0.797f, 0.797f), C(0.816f, 0.767f, 0.66f)) },
            { "grass11", (C(1f, 1f, 1f), C(0.765f, 0.765f, 0.765f)) },
            { "grass1_1_d", (C(0.811f, 0.83f, 0.817f), C(0.821f, 0.792f, 0.461f)) },
            { "grass_cut_dry", (C(1f, 1f, 1f), C(0.86f, 0.867f, 0.867f)) },
            { "romashka", (C(0.513f, 0.772f, 0.477f), C(0.824f, 0.79f, 0.466f)) },
        };

        // The same in late autumn and both springs, but for a few kinds with fresher colours in spring. The last is the wind's.
        private static readonly (Color Healthy, Color Dry, Color Wind) Bare = (C(0.851f, 0.851f, 0.851f), C(0.749f, 0.651f, 0.439f), C(0.651f, 0.651f, 0.651f));
        private static readonly (Color Healthy, Color Dry, Color Wind) Fresh = (C(0.686f, 0.749f, 0.651f), C(0.961f, 1f, 0.729f), C(0.698f, 0.6f, 0.502f));

        internal static void Ground(ESeason season, string key, ref Color healthy, ref Color dry, ref Color wind)
        {
            var palette = season == ESeason.Spring && key == "grass1_1_d" ? Fresh : Bare;
            if (season == ESeason.Summer)
            {
                var pair = SummerColors.TryGetValue(key, out var values) ? values : (Color.white, Color.white);
                palette = (pair.Item1, pair.Item2, wind);
            }
            palette.Healthy.a = healthy.a;
            palette.Dry.a = dry.a;
            palette.Wind.a = wind.a;
            (healthy, dry, wind) = palette;
        }

        private static bool IsAutumn(Color c)
        {
            return c.r > 0.95f && c.g > 0.55f && c.g < 0.68f && c.b < 0.02f;
        }

        private static Color C(float r, float g, float b)
        {
            return new Color(r, g, b, 1f);
        }
    }
}
