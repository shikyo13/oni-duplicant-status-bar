using System;

namespace DuplicantStatusBar.UI
{
    internal static class BoxLayoutCalculator
    {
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
                int topPadding = Math.Max(4, (int)Math.Ceiling(Math.Max(9f, (candidate + 4) * 0.28f) * 0.35f));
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
