using UnityEngine;
using DuplicantStatusBar.Data;

namespace DuplicantStatusBar.UI
{
    // Nine-pixel silhouettes stay legible on the smallest badges without
    // depending on the current language's font or emoji support.
    internal static class AlertIcons
    {
        private static readonly Sprite[] icons = new Sprite[(int)AlertType.LowBodyTemperature + 1];

        // These portrait markers are independent of the warning priority slots.
        private static Sprite suit;
        internal static Sprite Suit => suit != null ? suit :
            suit = Make("...###...", "..#####..", ".#######.", "##.....##", "##.....##", "##.....##", ".#######.", "..#...#..", "..#####..");

        private static Sprite skill;
        internal static Sprite Skill => skill != null ? skill : skill = MakeStar();

        internal static Sprite Get(AlertType type)
        {
            int i = (int)type;
            if (icons[i] == null)
                icons[i] = Draw(type);
            return icons[i];
        }

        private static Sprite Draw(AlertType type)
        {
            switch (type)
            {
                case AlertType.Suffocating: // lungs
                    return Make("....#....", "....#....", "..#.#.#..", ".##.#.##.", "###.#.###", "###.#.###", "###...###", ".##...##.", "..#...#..");
                case AlertType.LowHP:
                    return Make("...###...", "...###...", "...###...", "#########", "#########", "#########", "...###...", "...###...", "...###...");
                case AlertType.Incapacitated:
                    return Make(".........", ".##...##.", ".###.###.", "..#####..", "...###...", "..#####..", ".###.###.", ".##...##.", ".........");
                case AlertType.Stuck: // no entry
                    return Make("..#####..", ".##...##.", "##.....##", "##.....##", "#########", "#########", "##.....##", ".##...##.", "..#####..");
                case AlertType.Scalding:
                    return Make("....#....", "....##...", "...####..", ".#.####..", ".#######.", ".###.###.", ".##...##.", "..##.##..", "...###...");
                case AlertType.Hypothermia:
                    return Make("....#....", ".#..#..#.", "..#.#.#..", "...###...", "#########", "...###...", "..#.#.#..", ".#..#..#.", "....#....");
                case AlertType.LowBodyTemperature:
                    return Make("...###...", "...#.#...", "...#.#...", "...###...", "...###...", "..#####..", ".#######.", "..#####..", "...###...");
                case AlertType.Starving:
                    return Make(".........", ".#.#...#.", ".#.#..##.", ".#.#.###.", ".###.###.", "..#...##.", "..#...##.", "..#...##.", ".........");
                case AlertType.LowBattery:
                    return Make(".........", ".........", "########.", "#......#.", "#.##...##", "#......#.", "########.", ".........", ".........");
                case AlertType.LowGearOil:
                case AlertType.BladderUrgent:
                    return Make("....#....", "...###...", "...###...", "..#####..", ".#######.", ".#.#####.", ".##.####.", "..#####..", "...###...");
                case AlertType.GrindingGears:
                    return Make("...###...", ".#.###.#.", ".#######.", "###...###", "###...###", "###...###", ".#######.", ".#.###.#.", "...###...");
                case AlertType.Diseased:
                    return Make("...###...", "..#####..", ".#######.", ".#######.", "..#####..", "...###...", "..##.##..", ".##...##.", "..#...#..");
                case AlertType.Irradiated:
                    return Make("..#...#..", ".##...##.", "####.####", "###...###", "....#....", ".........", "...###...", "..#####..", "...###...");
                case AlertType.Overstressed:
                    return Make("....###..", "...###...", "..###....", ".#######.", ".######..", "....##...", "...##....", "..##.....", "..#......");
                case AlertType.Idle:
                    return Make("..#####..", ".##...##.", ".#....##.", ".....##..", "...###...", "...##....", ".........", "...##....", "...##....");
                default: return null;
            }
        }

        private static Sprite Make(params string[] rows)
        {
            // The whole texture fills the badge. Two empty texels on each side
            // leave room for the corners of the glyph and bilinear sampling.
            const int glyph = 9, pad = 2, size = glyph + 2 * pad;
            var pixels = new Color32[size * size];
            for (int y = 0; y < glyph; y++)
                for (int x = 0; x < glyph; x++)
                    if (rows[y][x] == '#')
                        pixels[(size - pad - 1 - y) * size + pad + x] = new Color32(255, 255, 255, 255);
            return MakeSprite(size, pixels);
        }

        private static Sprite MakeStar()
        {
            // A five-point outline keeps the tips and notches distinct beside the count.
            const int size = 32;
            var points = new[]
            {
                new Vector2(16f, 1f), new Vector2(20.4f, 10.9f), new Vector2(31.2f, 12.1f),
                new Vector2(23f, 19.5f), new Vector2(25.4f, 30.5f),
                new Vector2(16f, 25f), new Vector2(6.6f, 30.5f), new Vector2(9f, 19.5f),
                new Vector2(0.8f, 12.1f), new Vector2(11.6f, 10.9f)
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float scan = y + 0.5f;
                for (int x = 0; x < size; x++)
                {
                    bool inside = false;
                    var a = points[points.Length - 1];
                    foreach (var b in points)
                    {
                        if ((a.y > scan) != (b.y > scan) &&
                            x + 0.5f < a.x + (b.x - a.x) * (scan - a.y) / (b.y - a.y))
                            inside = !inside;
                        a = b;
                    }
                    if (inside)
                        pixels[(size - 1 - y) * size + x] = new Color32(255, 255, 255, 255);
                }
            }
            return MakeSprite(size, pixels);
        }

        private static Sprite MakeSprite(int size, Color32[] pixels)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f,
                0, SpriteMeshType.FullRect);
        }
    }
}
