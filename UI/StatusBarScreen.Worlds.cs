using System.Collections.Generic;
using UnityEngine;
using DuplicantStatusBar.Core;

namespace DuplicantStatusBar.UI
{
    public sealed partial class StatusBarScreen
    {
        private const string VerticalKey = "DSB_Vertical";
        internal bool Vertical { get; private set; }
        private string WidthKey => Vertical ? "DSB_VerticalW" : PW;
        private string HeightKey => Vertical ? "DSB_VerticalH" : PH;
        private readonly Dictionary<int, Vector2> verticalBoxes =
            new Dictionary<int, Vector2>();
        private Dictionary<int, Vector2> CurrentBoxes =>
            Vertical ? verticalBoxes : worldBoxSizes;

        internal void SetVertical(bool vertical)
        {
            if (vertical == Vertical) return;
            StoreCurrentWorldBoxSize();
            Vertical = vertical;
            PlayerPrefs.SetInt(VerticalKey, vertical ? 1 : 0);
            if (!CurrentBoxes.TryGetValue(lastActiveWorldId, out Vector2 box))
                box = new Vector2(PlayerPrefs.GetFloat(WidthKey, -1f), PlayerPrefs.GetFloat(HeightKey, -1f));
            barWidthPx = box.x;
            barHeightPx = box.y;
            ResetScrollForWorldChange();
            needsPostLayoutClamp = true;
        }

        private static int CurrentActiveWorldId()
        {
            return ClusterManager.Instance != null
                ? ClusterManager.Instance.activeWorldId
                : -1;
        }

        private void HandleActiveWorldChanged(int currentWorldId)
        {
            if (currentWorldId < 0)
                return;

            if (lastActiveWorldId == int.MinValue)
            {
                lastActiveWorldId = currentWorldId;
                return;
            }

            if (currentWorldId == lastActiveWorldId)
                return;

            StoreCurrentWorldBoxSize();
            int previousWorldId = lastActiveWorldId;
            lastActiveWorldId = currentWorldId;

            needsPostLayoutClamp = true;
            if (CurrentBoxes.TryGetValue(currentWorldId, out Vector2 savedBox))
            {
                barWidthPx = savedBox.x;
                barHeightPx = savedBox.y;
            }
            else
            {
                barWidthPx = -1f;
                barHeightPx = -1f;
            }

            lastDupeCount = -1;
            ResetScrollForWorldChange();
            DSBLog.Log("Screen", $"World changed {previousWorldId}->{currentWorldId}; box={barWidthPx:F0}x{barHeightPx:F0}");
        }

        private void StoreCurrentWorldBoxSize()
        {
            if (lastActiveWorldId >= 0)
                CurrentBoxes[lastActiveWorldId] = new Vector2(barWidthPx, barHeightPx);
        }

        private void ResetScrollForWorldChange()
        {
            if (scrollRect != null)
            {
                scrollRect.StopMovement();
                scrollRect.verticalNormalizedPosition = 1f;
            }
            if (contentRT != null)
                contentRT.anchoredPosition = Vector2.zero;
            MarkBarLayoutForRebuild();
        }
    }
}
