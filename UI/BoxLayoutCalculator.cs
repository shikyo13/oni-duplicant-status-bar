using System;

namespace DuplicantStatusBar.UI
{
    internal static class BoxLayoutCalculator
    {
        internal const int HeaderRowHeight = 20;

        internal static int BadgeLimit(int cardSize) => cardSize < 30 ? 2 : 3;

        // The card has three units of unused cell width on each side.
        // Keep at least one of them clear even with three urgent warnings.
        internal static float BadgeDiameter(int cardSize, int count, out float gap)
        {
            float growth = count == 1 ? 0.28f : count == 2 ? 0.24f : 0.21f;
            float diameter = Math.Min(22f, 9f + Math.Max(0, cardSize - 20) * growth * 0.55f);
            gap = Math.Max(3f, (float)Math.Round(diameter * 0.28f));
            return Math.Min(diameter, (cardSize + 4f - gap * (count - 1)) / count);
        }

        internal const float SkillBadgeAspect = 1.8f;

        internal static float StatusBadgeHeight(int cardSize, bool both)
        {
            float height = Math.Min(22f, 9f + (cardSize - 20) * 0.12f);
            // Keep a one-unit inset at each edge and three units between markers.
            return both ? Math.Min(height, (cardSize - 5f) / (SkillBadgeAspect + 1f)) : height;
        }

        internal static int TopPadding(int size) =>
            Math.Max(4, (int)Math.Ceiling(Math.Max(9f, (size + 4) * 0.28f) * 0.35f));

        // A single constrained axis keeps the configured portrait size. A box
        // with both axes fixed can shrink the card and scroll instead.
        internal static float MinimumWidth(int size, bool scroll) =>
            Math.Max(46, size + 10 + 8 + (scroll ? 12 : 0));

        internal static float MinimumHeight(int size, float header) =>
            header + size + 22 + TopPadding(size) + 4;

        internal static int FitColumns(float width, int size, bool scrollbar)
        {
            return Math.Max(1, (int)Math.Floor((width - 8f - (scrollbar ? 12f : 0f) + 4f) / (size + 14f)));
        }

        internal static void Calculate(float width, float height, int count, int minimumSize,
            out int size, out int columns, out bool scroll, out bool vertical, int maximumColumns = 0)
        {
            size = -1;
            columns = 1;
            int columnLimit = maximumColumns > 0 ? Math.Min(count, maximumColumns) : count;
            int maxColumns = Math.Min(columnLimit, FitColumns(width, minimumSize, false));
            for (int c = 1; c <= maxColumns; c++)
            {
                int rows = (int)Math.Ceiling((double)count / c);
                float fromWidth = (width - 8f + 4f) / c - 14f;
                int candidate = (int)Math.Floor(Math.Min(256f,
                    Math.Min(fromWidth, (height - 8f + 4f) / rows - 26f)));
                int topPadding = TopPadding(candidate);
                candidate = (int)Math.Floor(Math.Min(candidate,
                    (height - topPadding - 4f + 4f) / rows - 26f));
                // Do not turn a non-fitting candidate into a valid minimum-size one.
                // A wide box should fill its rows before wrapping. Tall boxes
                // retain the narrower layout on ties, including a single column.
                bool betterWidthUse = candidate == size && width >= height && c > columns;
                if (candidate >= minimumSize && (candidate > size || betterWidthUse))
                {
                    size = candidate;
                    columns = c;
                }
            }
            scroll = size < minimumSize;
            if (scroll)
            {
                size = minimumSize;
                columns = Math.Max(1, Math.Min(columnLimit, FitColumns(width, size, true)));
            }
            vertical = (int)Math.Ceiling((double)count / columns) > columns;
        }
    }
}
