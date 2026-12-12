using UnityEngine;
using DuplicantStatusBar.Core;
using DuplicantStatusBar.Data;

namespace DuplicantStatusBar.UI
{
    public sealed partial class StatusBarScreen
    {
        private readonly Vector3[] resizeGripCorners = new Vector3[4];

        private void LogVisibilityDiagnostic()
        {
            DSBLog.Log("Visibility", "--- diagnostic start ---");

            // Canvas state
            var canvasGO = canvasRT != null ? canvasRT.gameObject : null;
            var canvas = canvasGO != null ? canvasGO.GetComponent<Canvas>() : null;
            DSBLog.Log("Visibility", $"Canvas GO active={canvasGO?.activeSelf} Canvas enabled={canvas?.enabled} sortOrder={canvas?.sortingOrder}");
            var ecs = EffectiveCanvasSize();
            DSBLog.Log("Visibility", $"Canvas raw rect={canvasRT?.rect.size} effective={ecs} scale={canvasScaler?.scaleFactor}");

            // Parent chain - check if anything above us is disabled
            var t = canvasGO != null ? canvasGO.transform.parent : null;
            while (t != null)
            {
                if (!t.gameObject.activeSelf)
                    DSBLog.Log("Visibility", $"INACTIVE PARENT: {t.name}");
                t = t.parent;
            }

            DSBLog.Log("Visibility", $"ManagementScreen.Active={Patches.ManagementMenu_ToggleScreen_Patch.ActiveScreenName}");
            DSBLog.Log("Visibility", $"ManagementScreen.FullscreenActive={Patches.ManagementMenu_ToggleScreen_Patch.IsFullscreenScreenOpen}");
            DSBLog.Log("Visibility", $"GameUI.HideUI={DebugHandler.HideUI} ScreenshotMode={DebugHandler.ScreenshotMode} TimelapseMode={DebugHandler.TimelapseMode}");
            DSBLog.Log("Visibility", $"TutorialVideoScreenVisible={IsTutorialVideoScreenVisible()}");

            // Bar panel bounds
            if (barPanel != null)
            {
                var corners = new Vector3[4];
                barPanel.GetWorldCorners(corners);
                DSBLog.Log("Visibility", $"BarPanel rect={barPanel.rect.size} anchoredPos={barPanel.anchoredPosition}");
                DSBLog.Log("Visibility", $"BarPanel world corners: BL=({corners[0].x:F0},{corners[0].y:F0}) TR=({corners[2].x:F0},{corners[2].y:F0})");
            }

            // Scan all ScreenSpaceOverlay canvases for sort order conflicts
            var allCanvases = FindSceneObjects<Canvas>();
            foreach (var c in allCanvases)
            {
                if (c.renderMode == RenderMode.ScreenSpaceOverlay && c.sortingOrder >= 90)
                    DSBLog.Log("Visibility", $"Overlay canvas: \"{c.gameObject.name}\" sortOrder={c.sortingOrder} active={c.gameObject.activeInHierarchy}");
            }

            DSBLog.Log("Visibility", "--- diagnostic end ---");
        }

        private void LateUpdate()
        {
            // Hide the bar only while fullscreen UI owns the screen.
            bool hideForFullscreenManagement = Patches.ManagementMenu_ToggleScreen_Patch.IsFullscreenScreenOpen;
            bool hideForGameUI = DebugHandler.HideUI;
            bool hideForTutorialVideo = IsTutorialVideoScreenVisible();
            bool showCanvas = !hideForFullscreenManagement && !hideForGameUI && !hideForTutorialVideo;
            if (canvasRT != null)
                SetActiveIfChanged(canvasRT.gameObject, showCanvas);
            if (!showCanvas) return;

            // Track resize grip to BarPanel's bottom-right corner
            if (resizeGripRT == null || barPanel == null) return;

            if (isCollapsed)
            {
                SetActiveIfChanged(resizeGripRT.gameObject, false);
                return;
            }

            if (lastDupeCount <= 0)
            {
                SetActiveIfChanged(resizeGripRT.gameObject, false);
                return;
            }

            SetActiveIfChanged(resizeGripRT.gameObject, true);
            barPanel.GetWorldCorners(resizeGripCorners);
            resizeGripRT.position = resizeGripCorners[3];
        }

        private static void SetActiveIfChanged(GameObject go, bool active)
        {
            if (go != null && go.activeSelf != active)
                go.SetActive(active);
        }

        private static bool IsTutorialVideoScreenVisible()
        {
            var videoScreen = VideoScreen.Instance;
            return videoScreen != null
                && videoScreen.gameObject != null
                && videoScreen.gameObject.activeInHierarchy;
        }

        // ── Collapse ────────────────────────────────────────────

        private void ToggleCollapse()
        {
            isCollapsed = !isCollapsed;
            bool hasActiveDupes = DupeStatusTracker.ActiveWorldDupeCount > 0;
            bool showContent = !isCollapsed && lastDupeCount > 0;
            SetActiveIfChanged(scrollViewGO, showContent);
            if (isCollapsed || !hasActiveDupes)
                HideFilterButton();
            else
                UpdateGridLayout(lastDupeCount);
            collapseLabel.text = isCollapsed ? "+" : "\u2212";
            ApplyPanelSizeConstraints(showContent);
            needsPostLayoutClamp = true;
            SaveState();
            API.Internal.AlertRegistry.FireBarVisibilityChanged(!isCollapsed);
        }
    }
}
