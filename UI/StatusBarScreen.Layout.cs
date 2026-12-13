using UnityEngine;
using UnityEngine.UI;
using DuplicantStatusBar.Config;
using DuplicantStatusBar.Data;
using DSB = DuplicantStatusBar.Localization.STRINGS.DUPLICANTSTATUSBAR;

namespace DuplicantStatusBar.UI
{
    public sealed partial class StatusBarScreen
    {
        private void MarkBarLayoutForRebuild()
        {
            if (contentRT != null)
                LayoutRebuilder.MarkLayoutForRebuild(contentRT);
            if (barPanel != null)
                LayoutRebuilder.MarkLayoutForRebuild(barPanel);
        }

        // Use the target height during a layout change. The rect still has the
        // previous size until the canvas finishes arranging the header.
        private const int FilterRowHeight = 18;
        private bool stackedHeader;
        private TMPro.TextMeshProUGUI gripTMP;
        private LayoutElement collapseLE;
        private HeaderHint headerHint;
        private string headerText, shortHeaderText;
        private float titleWidth, titleTextWidth;
        private float HeaderHeight => BoxLayoutCalculator.HeaderRowHeight + (stackedHeader ? FilterRowHeight : 0);
        private int ConfiguredPortraitSize => Mathf.Clamp(StatusBarOptions.Instance.PortraitSize, MIN_CARD_SIZE, 96);
        private int ColumnLimit => Vertical ? 1 : StatusBarOptions.Instance.MaxDupesPerRow;
        private bool SingleColumnScrolls => lastDupeCount > AutoRowLimit();

        private int AutoRowLimit()
        {
            var opts = StatusBarOptions.Instance;
            int size = ConfiguredPortraitSize;
            float space = EffectiveCanvasSize().y - HeaderHeight - 5f - BoxLayoutCalculator.TopPadding(size);
            int fit = Mathf.Max(1, Mathf.FloorToInt(space / (size + 26)));
            return opts.MaxBarRows > 0 ? Mathf.Min(fit, Mathf.Clamp(opts.MaxBarRows, 1, 20)) : fit;
        }

        private void UpdateGridLayout(int dupeCount)
        {
            if (dupeCount <= 0)
            {
                ApplyEmptyLayout(DupeStatusTracker.ActiveWorldDupeCount > 0);
                return;
            }

            var opts = StatusBarOptions.Instance;
            float canvasW = EffectiveCanvasSize().x;
            // Also repair old undersized constraints on load and after option changes.
            bool box = barWidthPx > 0 && barHeightPx > 0;
            int minimum = box ? MIN_CARD_SIZE : ConfiguredPortraitSize;
            if (barWidthPx > 0)
                barWidthPx = Mathf.Max(barWidthPx, BoxLayoutCalculator.MinimumWidth(minimum, box || SingleColumnScrolls));
            if (barHeightPx > 0)
                barHeightPx = Mathf.Max(barHeightPx, BoxLayoutCalculator.MinimumHeight(minimum, BoxLayoutCalculator.HeaderRowHeight));
            UpdateHeaderRows(dupeCount, minimum);
            ApplyPanelSizeConstraints(!isCollapsed);
            if (scrollViewGO != null)
                SetActiveIfChanged(scrollViewGO, !isCollapsed);

            int size;
            int cols;
            bool needsScroll;
            bool flowVertical;

            bool wConstrained = barWidthPx > 0;
            bool hConstrained = barHeightPx > 0;

            if (wConstrained && hConstrained)
            {
                // BOX MODE: derive card size from bounding box
                float headerH = HeaderHeight;
                DeriveLayout(barWidthPx, barHeightPx - headerH, dupeCount, ColumnLimit,
                    out size, out cols, out needsScroll, out flowVertical);
                cols = ApplyColumnLimit(cols, dupeCount);
            }
            else if (wConstrained)
            {
                // WIDTH-ONLY: PortraitSize cards, derive cols from width
                size = Mathf.Clamp(opts.PortraitSize, MIN_CARD_SIZE, 96);
                int cellW = size + 10;
                int fitCols = Mathf.Max(1, Mathf.FloorToInt((barWidthPx - 8 + 4) / (cellW + 4)));
                cols = ApplyColumnLimit(Mathf.Clamp(fitCols, 1, dupeCount), dupeCount);
                needsScroll = false;
                flowVertical = false;
            }
            else if (hConstrained)
            {
                // HEIGHT-ONLY: PortraitSize cards, derive visible rows from height
                size = Mathf.Clamp(opts.PortraitSize, MIN_CARD_SIZE, 96);
                int cellH = size + 22;
                float headerH = HeaderHeight;
                float contentH = barHeightPx - headerH;
                int padTopTmp = BoxLayoutCalculator.TopPadding(size);
                int visibleRows = Mathf.Max(1, Mathf.FloorToInt(
                    (contentH - padTopTmp - 4 + 4) / (cellH + 4)));
                cols = Mathf.CeilToInt((float)dupeCount / visibleRows);
                // Cap columns by canvas width
                int cellW = size + 10;
                float layoutW = GetMaxAutoWidth(canvasW, opts);
                int maxFitCols = Mathf.Max(1, Mathf.FloorToInt((layoutW - 8 + 4) / (cellW + 4)));
                cols = ApplyColumnLimit(Mathf.Clamp(cols, 1, Mathf.Min(maxFitCols, dupeCount)), dupeCount);
                int actualRows = Mathf.CeilToInt((float)dupeCount / cols);
                needsScroll = actualRows > visibleRows;
                flowVertical = false;
            }
            else
            {
                // AUTO MODE: use PortraitSize, fit canvas width, show all rows
                size = Mathf.Clamp(opts.PortraitSize, MIN_CARD_SIZE, 96);
                int totalW_auto = size + 10;
                float layoutW = GetMaxAutoWidth(canvasW, opts);
                int fitCols = Mathf.Max(1, Mathf.FloorToInt((layoutW - 8 + 4) / (totalW_auto + 4)));
                cols = ApplyColumnLimit(Mathf.Min(fitCols, dupeCount), dupeCount);
                needsScroll = false;
                flowVertical = false;
            }

            // Apply to grid
            lastComputedSize = size;
            int totalW = size + 10;
            int totalH = size + 22;
            grid.cellSize = new Vector2(totalW, totalH);

            int padding = BoxLayoutCalculator.TopPadding(size);
            // Assigning even an equal RectOffset invalidates the whole grid.
            if (grid.padding.top != padding)
                grid.padding = new RectOffset(4, 4, padding, 4);
            int rows = Mathf.CeilToInt((float)dupeCount / cols);

            // Viewport dimensions
            int spacing = (int)grid.spacing.y;
            int hSpacing = (int)grid.spacing.x;

            int displayRows = rows;
            if (hConstrained)
            {
                int fitRows = Mathf.Max(1, Mathf.FloorToInt(
                    (barHeightPx - HeaderHeight
                     - grid.padding.top - grid.padding.bottom + spacing) / (totalH + spacing)));
                if (rows > fitRows || needsScroll)
                {
                    displayRows = Mathf.Min(rows, fitRows);
                    needsScroll = rows > displayRows;
                }
            }
            displayRows = ApplyRowLimit(displayRows, rows, ref needsScroll,
                !hConstrained);

            if (needsScroll && wConstrained)
            {
                cols = Mathf.Min(cols, BoxLayoutCalculator.FitColumns(barWidthPx, size, true));
                rows = Mathf.CeilToInt((float)dupeCount / cols);
                flowVertical = rows > cols;
            }
            grid.constraintCount = cols;
            grid.startAxis = flowVertical ? GridLayoutGroup.Axis.Vertical : GridLayoutGroup.Axis.Horizontal;

            float viewH = displayRows * (totalH + spacing) - spacing
                         + grid.padding.top + grid.padding.bottom;
            float viewW = cols * totalW + Mathf.Max(0, cols - 1) * hSpacing
                        + grid.padding.left + grid.padding.right;
            if (needsScroll) viewW += 12f;
            viewW = wConstrained ? barWidthPx : Mathf.Max(46f, viewW);
            if (hConstrained) viewH = barHeightPx - HeaderHeight;

            scrollViewLayout.preferredHeight = Mathf.Max(0, viewH);
            scrollViewLayout.preferredWidth = viewW;
            scrollRect.vertical = needsScroll;
            if (scrollRect.viewport != null)
                scrollRect.viewport.offsetMax = new Vector2(needsScroll ? -12f : 0f, 0f);
            SetActiveIfChanged(scrollbarGO, needsScroll);

            if (isCollapsed) HideFilterButton();
            else UpdateFilterButton(viewW);
        }

        private void ApplyEmptyLayout(bool keepFilterAvailable)
        {
            ApplyPanelSizeConstraints(false);
            var opts = StatusBarOptions.Instance;
            int size = Mathf.Clamp(opts.PortraitSize, MIN_CARD_SIZE, 96);
            lastComputedSize = size;

            if (grid != null)
            {
                grid.cellSize = new Vector2(size + 10, size + 22);
                grid.constraintCount = 1;
                grid.startAxis = GridLayoutGroup.Axis.Horizontal;
            }
            if (scrollViewLayout != null)
            {
                scrollViewLayout.preferredWidth = 0f;
                scrollViewLayout.preferredHeight = 0f;
            }
            if (scrollRect != null)
                scrollRect.vertical = false;
            if (scrollbarGO != null)
                SetActiveIfChanged(scrollbarGO, false);
            if (scrollViewGO != null)
                SetActiveIfChanged(scrollViewGO, false);
            stackedHeader = false;
            if (keepFilterAvailable && !isCollapsed)
            {
                UpdateFilterLabel();
                UpdateFilterButton(float.PositiveInfinity);
            }
            else
                HideFilterButton();
            MarkBarLayoutForRebuild();
        }

        private int lastFilterCount = -1;
        private string fullFilterText;
        private string shortFilterText;
        private float shortFilterWidth;
        private string compactFilterText;
        private string compactTitle;

        private void UpdateFilterLabel()
        {
            int count = SortFilterPopup.ActiveFilterCount;
            if (lastFilterCount != count)
            {
                lastFilterCount = count;
                fullFilterText = (string)DSB.UI.POPUP_SORTFILTER + (count > 0 ? $" ({count})" : "");
                shortFilterText = "▼ " + (string)DSB.UI.MENU_COMPACT + (count > 0 ? $" {count}" : "");
                compactFilterText = count > 0 ? $"▼{count}" : "▼";
                filterFullWidth = MeasureFilterWidth(fullFilterText);
                shortFilterWidth = filterTMP.GetPreferredValues(shortFilterText).x;
                headerHint.text = headerText + "\n" + fullFilterText;
                filterTMP.color = count > 0 ? ColorUtil.Hex(ColorUtil.Gold) : Color.white;
            }
        }

        private void UpdateHeaderRows(int dupeCount, int minimum)
        {
            UpdateFilterLabel();
            // A sidebar has a dedicated Sort/Filter row. Leave enough height for
            // a complete card when the user deliberately makes a short box.
            bool narrow = barWidthPx > 0 ? barWidthPx < filterFullWidth + titleWidth + 34f
                : ColumnLimit == 1 || dupeCount == 1;
            bool fits = barHeightPx <= 0 || barHeightPx >=
                BoxLayoutCalculator.MinimumHeight(minimum, BoxLayoutCalculator.HeaderRowHeight + FilterRowHeight);
            stackedHeader = !isCollapsed && narrow && fits;
        }

        private void UpdateFilterButton(float width)
        {
            if (filterBtnGO == null) return;
            bool full = !stackedHeader && width >= filterFullWidth + titleWidth + 34f;
            const int minimumTitle = 26; // Three full-width glyphs at 8 pt, plus breathing room.
            int arrowWidth = lastFilterCount > 0 ? 22 : 14;
            // With only one row, combine the title and menu when the two gaps,
            // insets and collapse button leave too little space for both labels.
            bool tiny = !stackedHeader && width < arrowWidth + minimumTitle + 26;
            int inset = full ? 6 : tiny ? 1 : 2;
            int collapseWidth = tiny ? 12 : 16;
            if (stackedHeader)
                collapseWidth = Mathf.Clamp(Mathf.FloorToInt((width - minimumTitle) / 2f), 10, 16);
            float buttonWidth;
            if (stackedHeader) buttonWidth = width - 2 * inset;
            else if (full) buttonWidth = filterFullWidth;
            else if (tiny) buttonWidth = width - 2 * inset - collapseWidth - 2f;
            else buttonWidth = arrowWidth;

            // Balance the collapse button with the same space on the left so
            // the two labels share the center of the entire sidebar.
            int padLeft = stackedHeader ? collapseWidth : Mathf.CeilToInt(inset + buttonWidth + 2f);
            int padRight = stackedHeader ? 0 : inset;
            int spacing = stackedHeader ? 0 : 4;
            SetCollapseWidth(collapseWidth);
            headerHLG.spacing = spacing;
            SetActiveIfChanged(filterBtnGO, true);
            SetActiveIfChanged(gripLE.gameObject, !tiny);
            float available = Mathf.Max(0f, width - padLeft - padRight - collapseWidth - spacing);
            gripLE.preferredWidth = Mathf.Min(titleWidth, available);
            string title = FitsHeader(titleTextWidth, available) ? headerText : shortHeaderText;
            if (gripTMP.text != title) gripTMP.text = title;
            var titleAlignment = stackedHeader ? TMPro.TextAlignmentOptions.Center : TMPro.TextAlignmentOptions.MidlineLeft;
            if (gripTMP.alignment != titleAlignment) gripTMP.alignment = titleAlignment;

            string text = compactFilterText;
            if (full || (stackedHeader && FitsHeader(filterFullWidth - 8f, buttonWidth)))
                text = fullFilterText;
            else if (stackedHeader && FitsHeader(shortFilterWidth, buttonWidth, 8f))
                text = shortFilterText;
            else if (tiny && lastFilterCount == 0)
                text = compactTitle;
            float minimumFont = tiny ? 7f : 8f;
            if (filterTMP.fontSizeMin != minimumFont) filterTMP.fontSizeMin = minimumFont;
            if (filterTMP.text != text) filterTMP.text = text;
            bool needsHint = tiny || title != headerText || text != fullFilterText;
            if (headerHint.enabled != needsHint) headerHint.enabled = needsHint;
            var alignment = stackedHeader || tiny ? TMPro.TextAlignmentOptions.Center : TMPro.TextAlignmentOptions.MidlineLeft;
            if (filterTMP.alignment != alignment) filterTMP.alignment = alignment;
            var rt = (RectTransform)filterBtnGO.transform;
            var anchor = stackedHeader ? Vector2.zero : new Vector2(0f, 1f);
            if (rt.anchorMax != anchor) rt.anchorMax = anchor;
            rt.anchoredPosition = new Vector2(inset, stackedHeader ? FilterRowHeight * 0.5f + 1f : 0f);
            rt.sizeDelta = new Vector2(buttonWidth, stackedHeader ? FilterRowHeight : 0f);
            SetHeaderPadding(padLeft, padRight);
        }

        // Widths are measured at the 13-point maximum only on build/count changes.
        // Prefer a short translation over squeezing the full name down to 8 pt.
        private static bool FitsHeader(float measured, float available, float minimum = 10f) =>
            measured * minimum <= (available - 1f) * 13f;

        private void SetCollapseWidth(int width)
        {
            if (collapseLE.preferredWidth == width) return;
            collapseLE.preferredWidth = width;
            collapseLabel.fontSize = Mathf.Min(14, width);
        }

        private void HideFilterButton()
        {
            if (filterBtnGO != null) SetActiveIfChanged(filterBtnGO, false);
            stackedHeader = false;
            if (gripLE != null)
            {
                if (headerHint.enabled) headerHint.enabled = false;
                SetCollapseWidth(16);
                headerHLG.spacing = 4;
                gripTMP.text = headerText;
                gripTMP.alignment = TMPro.TextAlignmentOptions.MidlineLeft;
                gripLE.preferredWidth = titleWidth;
                SetActiveIfChanged(gripLE.gameObject, true);
            }
            SetHeaderPadding(6, 6);
        }

        private void SetHeaderPadding(int left, int right)
        {
            if (headerHLG == null) return;
            var pad = headerHLG.padding;
            int bottom = 3 + (stackedHeader ? FilterRowHeight : 0);
            if (pad.left != left || pad.right != right || pad.bottom != bottom)
                headerHLG.padding = new RectOffset(left, right, pad.top, bottom);
        }

        private int ApplyColumnLimit(int cols, int dupeCount)
        {
            int maxDupes = Mathf.Max(1, dupeCount);
            int limited = Mathf.Clamp(cols, 1, maxDupes);
            if (ColumnLimit > 0)
                limited = Mathf.Min(limited, Mathf.Clamp(ColumnLimit, 1, 100));
            return Mathf.Clamp(limited, 1, maxDupes);
        }

        private int ApplyRowLimit(int displayRows, int totalRows,
            ref bool needsScroll, bool honorMaxRows)
        {
            int limitedRows = Mathf.Max(1, displayRows);
            if (honorMaxRows)
            {
                int maxRows = AutoRowLimit();
                if (limitedRows > maxRows)
                    limitedRows = maxRows;
                if (totalRows > maxRows)
                    needsScroll = true;
            }
            return limitedRows;
        }

        private static float GetMaxAutoWidth(float canvasW, StatusBarOptions opts)
        {
            int percent = Mathf.Clamp(opts.MaxBarWidth, 10, 100);
            float minWidth = MIN_CARD_SIZE + 10 + 8;
            return Mathf.Max(minWidth, canvasW * percent / 100f);
        }

        private static void DeriveLayout(float W, float H, int N, int maximumColumns,
            out int size, out int cols, out bool needsScroll, out bool flowVertical)
        {
            BoxLayoutCalculator.Calculate(W, H, N, MIN_CARD_SIZE,
                out size, out cols, out needsScroll, out flowVertical, maximumColumns);
        }

        internal void ComputeContentPreferredSizes(float constraintW, float constraintH,
            out float contentW, out float contentH)
        {
            int N = lastDupeCount;
            if (N <= 0)
            {
                contentW = 0f;
                contentH = 0f;
                return;
            }

            float headerH = HeaderHeight;
            var opts = StatusBarOptions.Instance;
            float canvasW = EffectiveCanvasSize().x;

            bool wCon = constraintW > 0;
            bool hCon = constraintH > 0;
            int sz, c;
            bool scroll;

            if (wCon && hCon)
            {
                // Box mode
                DeriveLayout(constraintW, constraintH - headerH, N, ColumnLimit,
                    out sz, out c, out scroll, out _);
                c = ApplyColumnLimit(c, N);
            }
            else if (wCon)
            {
                // Width-only
                sz = Mathf.Clamp(opts.PortraitSize, MIN_CARD_SIZE, 96);
                int cellW = sz + 10;
                c = Mathf.Clamp(
                    Mathf.Max(1, Mathf.FloorToInt((constraintW - 8 + 4) / (cellW + 4))),
                    1, N);
                c = ApplyColumnLimit(c, N);
                scroll = false;
            }
            else if (hCon)
            {
                // Height-only
                sz = Mathf.Clamp(opts.PortraitSize, MIN_CARD_SIZE, 96);
                int cellH = sz + 22;
                int padTopTmp = BoxLayoutCalculator.TopPadding(sz);
                int visRows = Mathf.Max(1, Mathf.FloorToInt(
                    (constraintH - headerH - padTopTmp - 4 + 4) / (cellH + 4)));
                c = Mathf.CeilToInt((float)N / visRows);
                int cellW = sz + 10;
                float layoutW = GetMaxAutoWidth(canvasW, opts);
                int maxFit = Mathf.Max(1, Mathf.FloorToInt((layoutW - 8 + 4) / (cellW + 4)));
                c = Mathf.Clamp(c, 1, Mathf.Min(maxFit, N));
                c = ApplyColumnLimit(c, N);
                int actualRows = Mathf.CeilToInt((float)N / c);
                scroll = actualRows > visRows;
            }
            else
            {
                // Auto
                sz = Mathf.Clamp(opts.PortraitSize, MIN_CARD_SIZE, 96);
                int cellW = sz + 10;
                float layoutW = GetMaxAutoWidth(canvasW, opts);
                c = Mathf.Min(
                    Mathf.Max(1, Mathf.FloorToInt((layoutW - 8 + 4) / (cellW + 4))),
                    N);
                c = ApplyColumnLimit(c, N);
                scroll = false;
            }

            int tW = sz + 10, tH = sz + 22;
            int r = Mathf.CeilToInt((float)N / c);
            int padTop = BoxLayoutCalculator.TopPadding(sz);

            int displayR = r;
            if (hCon)
            {
                int cellH = sz + 22;
                int fitRows = Mathf.Max(1, Mathf.FloorToInt(
                    (constraintH - headerH - padTop - 4 + 4) / (cellH + 4)));
                if (r > fitRows || scroll)
                {
                    displayR = Mathf.Min(r, fitRows);
                    scroll = r > displayR;
                }
            }
            displayR = ApplyRowLimit(displayR, r, ref scroll, !hCon);

            contentW = c * tW + Mathf.Max(0, c - 1) * 4 + 4 + 4;
            if (scroll) contentW += 12f;
            contentH = displayR * (tH + 4) - 4 + padTop + 4;
            contentW = wCon ? constraintW : Mathf.Max(46f, contentW);
            if (hCon) contentH = Mathf.Max(0, constraintH - headerH);
        }

        internal float GetCurrentBoxWidth()
        {
            return scrollViewLayout != null ? scrollViewLayout.preferredWidth : 200f;
        }

        internal float GetCurrentBoxHeight()
        {
            return scrollViewLayout != null
                ? scrollViewLayout.preferredHeight + HeaderHeight
                : 100f;
        }
    }
}
