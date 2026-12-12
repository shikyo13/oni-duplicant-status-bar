using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DuplicantStatusBar.UI
{
    public sealed partial class StatusBarScreen
    {
        // ── Drag (EventSystem-driven) ─────────────────────────────

        private sealed class HeaderDragHandler : MonoBehaviour,
            IPointerDownHandler, IDragHandler, IEndDragHandler
        {
            internal StatusBarScreen screen;
            private Vector2 dragStartLocal;
            private Vector2 dragStartAnchored;

            public void OnPointerDown(PointerEventData e)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    screen.canvasRT, e.position, null, out dragStartLocal);
                dragStartAnchored = screen.barPanel.anchoredPosition;
            }

            public void OnDrag(PointerEventData e)
            {
                RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    screen.canvasRT, e.position, null, out Vector2 current);
                screen.barPanel.anchoredPosition =
                    dragStartAnchored + (current - dragStartLocal);
            }

            public void OnEndDrag(PointerEventData e)
            {
                screen.ClampPanelPosition();
                screen.SaveState();
            }
        }

        // ── Resize (EventSystem-driven) ──────────────────────────

        private sealed class ResizeHandle : MonoBehaviour,
            IPointerDownHandler, IDragHandler, IPointerUpHandler
        {
            internal StatusBarScreen screen;
            private float startY;
            private float startBarHeightPx;
            private float startX;
            private float startBarWidthPx;
            private bool xActivated;
            private bool yActivated;
            private const float DEAD_ZONE = 5f;

            public void OnPointerDown(PointerEventData e)
            {
                startY = e.position.y;
                startX = e.position.x;
                // Start from the visible corner, not a saved constraint or a
                // content size that changes as portraits reflow during the drag.
                startBarWidthPx = screen.barPanel.rect.width;
                startBarHeightPx = screen.barPanel.rect.height;
                xActivated = false;
                yActivated = false;
                screen.isDraggingResize = true;
                if (screen.panelFitter != null)
                {
                    screen.panelFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
                    screen.panelFitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
                }
            }

            public void OnDrag(PointerEventData e)
            {
                var ecz = screen.EffectiveCanvasSize();
                float canvasW = ecz.x;
                float canvasH = ecz.y;
                float panelLeft = screen.barPanel.anchoredPosition.x;
                float panelTop  = -screen.barPanel.anchoredPosition.y;

                float sf = screen.canvasScaler != null ? screen.canvasScaler.scaleFactor : 1f;
                float deltaX = (e.position.x - startX) / sf;
                float deltaY = (startY - e.position.y) / sf;

                // Sticky dead zone: once activated, stays active for this drag
                if (!xActivated && Mathf.Abs(deltaX) > DEAD_ZONE) xActivated = true;
                if (!yActivated && Mathf.Abs(deltaY) > DEAD_ZONE) yActivated = true;

                bool box = (xActivated || screen.barWidthPx > 0) && (yActivated || screen.barHeightPx > 0);
                int size = box ? MIN_CARD_SIZE : screen.ConfiguredPortraitSize;
                float minW = BoxLayoutCalculator.MinimumWidth(size, box || screen.SingleColumnScrolls);
                float maxW = Mathf.Max(minW, canvasW - panelLeft);
                float minH = BoxLayoutCalculator.MinimumHeight(size, BoxLayoutCalculator.HeaderRowHeight);
                float maxH = Mathf.Max(minH, canvasH - panelTop);

                // Only update activated axes; preserve current value (may be -1) otherwise
                float newW, newH;
                if (xActivated)
                {
                    newW = Mathf.Clamp(startBarWidthPx + deltaX, minW, maxW);
                }
                else
                {
                    newW = screen.barWidthPx;
                }

                if (yActivated)
                {
                    newH = Mathf.Clamp(startBarHeightPx + deltaY, minH, maxH);
                }
                else
                {
                    newH = screen.barHeightPx;
                }

                if (!Mathf.Approximately(newW, screen.barWidthPx) ||
                    !Mathf.Approximately(newH, screen.barHeightPx))
                {
                    screen.barWidthPx = newW;
                    screen.barHeightPx = newH;
                }

                // Direct panel sizing (CSF is disabled during drag)
                if (screen.scrollViewLayout != null && screen.lastDupeCount > 0)
                {
                    screen.ComputeContentPreferredSizes(newW, newH,
                        out float cW, out float cH);
                    screen.scrollViewLayout.preferredWidth = cW;
                    screen.scrollViewLayout.preferredHeight = Mathf.Max(0, cH);

                }

                // The grip follows the outer panel. Keep it at the pointer's
                // original grab offset instead of snapping it to whole cards.
                // Freeze the untouched axis visually while retaining its auto mode.
                screen.barPanel.sizeDelta = new Vector2(
                    xActivated ? newW : startBarWidthPx,
                    yActivated ? newH : startBarHeightPx);
            }

            public void OnPointerUp(PointerEventData e)
            {
                screen.isDraggingResize = false;
                screen.ApplyPanelSizeConstraints(!screen.isCollapsed && screen.lastDupeCount > 0);
                screen.ClampPanelPosition();
                screen.needsPostLayoutClamp = true;
                screen.StoreCurrentWorldBoxSize();
                PlayerPrefs.SetFloat(screen.WidthKey, screen.barWidthPx);
                PlayerPrefs.SetFloat(screen.HeightKey, screen.barHeightPx);
                PlayerPrefs.Save();
            }
        }

        internal void ApplyPanelSizeConstraints(bool hasContent)
        {
            if (isDraggingResize || panelFitter == null || barPanel == null) return;
            bool fixedWidth = hasContent && barWidthPx > 0;
            bool fixedHeight = hasContent && barHeightPx > 0;
            panelFitter.horizontalFit = fixedWidth ? ContentSizeFitter.FitMode.Unconstrained : ContentSizeFitter.FitMode.PreferredSize;
            panelFitter.verticalFit = fixedHeight ? ContentSizeFitter.FitMode.Unconstrained : ContentSizeFitter.FitMode.PreferredSize;
            barPanel.sizeDelta = new Vector2(fixedWidth ? barWidthPx : barPanel.sizeDelta.x,
                fixedHeight ? barHeightPx : barPanel.sizeDelta.y);
        }

        private void ClampPanelPosition()
        {
            if (barPanel == null || canvasRT == null) return;
            var cv  = EffectiveCanvasSize();
            var sz  = barPanel.rect.size;
            var pos = barPanel.anchoredPosition;
            pos.x = Mathf.Clamp(pos.x, 0f, Mathf.Max(0f, cv.x - sz.x));
            pos.y = Mathf.Clamp(pos.y, -Mathf.Max(0f, cv.y - sz.y), 0f);
            barPanel.anchoredPosition = pos;
        }
    }
}
