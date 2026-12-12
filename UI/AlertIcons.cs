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
            suit = Make("..#####..", ".#######.", ".##...##.", "##.....##", "##.....##", ".#######.", "..#####..", ".##...##.", "####.####");

        private static Sprite skill;
        internal static Sprite Skill => skill != null ? skill :
            skill = Make("....#....", "....#....", "...###...", "#########", ".#######.", "..#####..", "..##.##..", ".##...##.", ".#.....#.");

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
                    return Make("....#....", "....#....", "..#.#.#..", ".##.#.##.", ".##.#.##.", "###.#.###", "###...###", "###...###", ".#.....#.");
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
                    return Make(".#.#.#.#.", ".#.#.#.#.", ".#.#.###.", ".###.###.", "..#..###.", "..#...##.", "..#...##.", "..#...##.", "..#...##.");
                case AlertType.LowBattery:
                    return Make(".........", ".........", "########.", "#......#.", "#.##...##", "#......#.", "########.", ".........", ".........");
                case AlertType.LowGearOil:
                case AlertType.BladderUrgent:
                    return Make("....#....", "...###...", "...###...", "..#####..", ".#######.", ".#.#####.", ".##.####.", "..#####..", "...###...");
                case AlertType.GrindingGears:
                    return Make("...###...", ".#.###.#.", ".#######.", "###...###", "###...###", "###...###", ".#######.", ".#.###.#.", "...###...");
                case AlertType.Diseased:
                    return Make("...###...", "..#####..", ".#######.", ".#######.", "...###...", "..##.##..", ".##...##.", "##.....##", ".........");
                case AlertType.Irradiated:
                    return Make(".........", ".##...##.", "####.####", "###...###", "....#....", ".........", "...###...", "..#####..", "...###...");
                case AlertType.Overstressed:
                    return Make("....###..", "...###...", "..###....", ".#######.", ".######..", "....##...", "...##....", "..##.....", "..#......");
                case AlertType.Idle:
                    return Make("..#####..", ".##...##.", ".#....##.", ".....##..", "...###...", "...##....", ".........", "...##....", "...##....");
                default: return null;
            }
        }

        private static Sprite Make(params string[] rows)
        {
            const int size = 9;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    if (rows[y][x] == '#')
                        pixels[(size - y - 1) * size + x] = new Color32(255, 255, 255, 255);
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
