using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using DuplicantStatusBar.Config;
using DuplicantStatusBar.Core;
using DuplicantStatusBar.Data;
using DSB = DuplicantStatusBar.Localization.STRINGS.DUPLICANTSTATUSBAR;

namespace DuplicantStatusBar.UI
{
    public static class DupeTooltip
    {
        private static GameObject tooltipGO;
        private static TMPro.TextMeshProUGUI tooltipText;
        private static RectTransform tooltipRT;
        private static RectTransform activeAnchor;
        private static readonly Vector3[] corners = new Vector3[4];
        private static MinionIdentity activeIdentity;
        private static readonly StringBuilder sb = new StringBuilder(256);

        // Pooled animated alert text elements
        private const int MAX_ALERT_SLOTS = 5;
        private static TMPro.TextMeshProUGUI[] alertTexts;
        private static AlertType[] activeAlertTypes;
        private static int activeAlertCount;
        private static API.Experimental.AlertRegistration[] customSlots;
        private static TMPro.TextMeshProUGUI overflowText;
        private static float[] alertTimers;

        // Animation state
        private static TooltipAnimationDriver driverComponent;
        private static int overjoyedSlot = -1;
        private static float rainbowHue;
        private static float rainbowPulse;

        // Reflection cache for ForceMeshUpdate (Unity 2020.3 vs Unity 6 compat)
        private static MethodInfo _forceMeshUpdate;
        private static bool _forceMeshSearched;

        public static void Init(Transform canvasRoot)
        {
            var panel = new GameObject("DSB_Tooltip");
            panel.transform.SetParent(canvasRoot, false);
            tooltipRT = panel.AddComponent<RectTransform>();
            tooltipRT.pivot = new Vector2(0.5f, 1f);

            var bg = panel.AddComponent<Image>();
            bg.sprite = DupePortraitWidget.RoundedRect;
            bg.type = Image.Type.Sliced;
            bg.color = ColorUtil.WithAlpha(ColorUtil.CardBg, 0.95f);
            bg.raycastTarget = false;

            var vlg = panel.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 8, 8);
            vlg.childForceExpandWidth = false;
            vlg.childForceExpandHeight = false;

            var fitter = panel.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Main tooltip text
            var textGO = new GameObject("Text");
            textGO.transform.SetParent(panel.transform, false);
            tooltipText = textGO.AddComponent<TMPro.TextMeshProUGUI>();
            tooltipText.fontSize = 14;
            tooltipText.color = ColorUtil.TextPrimary;
            var gameFont = StatusBarScreen.GameFont;
            if (gameFont != null) tooltipText.font = gameFont;
            tooltipText.alignment = TMPro.TextAlignmentOptions.TopLeft;
            tooltipText.richText = true;
            tooltipText.raycastTarget = false;

            // Pooled alert text elements (animated per-alert)
            alertTexts = new TMPro.TextMeshProUGUI[MAX_ALERT_SLOTS];
            activeAlertTypes = new AlertType[MAX_ALERT_SLOTS];
            alertTimers = new float[MAX_ALERT_SLOTS];
            customSlots = new API.Experimental.AlertRegistration[MAX_ALERT_SLOTS];

            for (int i = 0; i < MAX_ALERT_SLOTS; i++)
            {
                var alertGO = new GameObject($"AlertText{i}");
                alertGO.transform.SetParent(panel.transform, false);
                var tmp = alertGO.AddComponent<TMPro.TextMeshProUGUI>();
                tmp.fontSize = 14;
                tmp.color = Color.white;
                if (gameFont != null) tmp.font = gameFont;
                tmp.alignment = TMPro.TextAlignmentOptions.TopLeft;
                tmp.richText = false;
                tmp.raycastTarget = false;

                // Enable glow on each element's material instance
                var mat = tmp.fontMaterial;
                mat.SetFloat(TMPro.ShaderUtilities.ID_GlowPower, 0.4f);
                mat.SetFloat(TMPro.ShaderUtilities.ID_GlowOffset, 0.5f);
                mat.SetFloat(TMPro.ShaderUtilities.ID_GlowOuter, 0.5f);
                mat.SetColor(TMPro.ShaderUtilities.ID_GlowColor, Color.white);
                mat.EnableKeyword("GLOW_ON");

                alertGO.SetActive(false);
                alertTexts[i] = tmp;
            }

            var more = new GameObject("MoreAlerts");
            more.transform.SetParent(panel.transform, false);
            overflowText = more.AddComponent<TMPro.TextMeshProUGUI>();
            overflowText.fontSize = 13;
            overflowText.color = ColorUtil.TextMuted;
            overflowText.raycastTarget = false;
            overflowText.richText = false;
            more.SetActive(false);

            driverComponent = panel.AddComponent<TooltipAnimationDriver>();
            driverComponent.enabled = false;

            tooltipGO = panel;
            tooltipGO.SetActive(false);
        }

        public static void Show(DupeSnapshot snap, RectTransform anchor)
        {
            if (tooltipGO == null || anchor == null) return;

            bool sameSubject = tooltipGO.activeSelf && activeAnchor == anchor
                && activeIdentity == snap.Identity;
            activeAnchor = anchor;
            activeIdentity = snap.Identity;

            tooltipGO.SetActive(true);
            tooltipGO.transform.SetAsLastSibling();

            sb.Clear();
            sb.Append($"<b>{snap.Name}</b>");
            int namesake = DupeStatusTracker.NameIndex(snap);
            if (namesake > 0) sb.Append(" #").Append(namesake);
            sb.AppendLine();
            var task = string.IsNullOrEmpty(snap.ChoreDescription)
                ? (string)DSB.UI.TOOLTIP_IDLE
                : snap.ChoreDescription;
            sb.AppendLine($"{DSB.UI.TOOLTIP_TASK} {task}");
            if (StatusBarOptions.Instance.ShowSkillPointsInTooltip && snap.AvailableSkillPoints > 0)
            {
                var spc = ColorUtil.ToHtml(ColorUtil.Gold);
                sb.AppendLine($"{DSB.UI.TOOLTIP_SKILLPOINTS} <color=#{spc}>{snap.AvailableSkillPoints} {DSB.UI.TOOLTIP_SKILLPOINTS_AVAILABLE}</color>");
            }
            AppendEquipmentLines(snap);
            sb.AppendLine();

            var sc = ColorUtility.ToHtmlStringRGB(DupePortraitWidget.TierColor(snap.Tier));
            sb.AppendLine($"{DSB.UI.TOOLTIP_STRESS} <color=#{sc}>{snap.StressPercent:F0}%</color>");

            var hc = snap.HealthPercent >= 100f ? ColorUtil.ToHtml(ColorUtil.Green)
                   : snap.HealthPercent >= 60f  ? ColorUtil.ToHtml(ColorUtil.Amber)
                   : snap.HealthPercent >= 30f  ? ColorUtil.ToHtml(ColorUtil.Orange)
                   : ColorUtil.ToHtml(ColorUtil.Red);
            sb.AppendLine($"{DSB.UI.TOOLTIP_HEALTH} <color=#{hc}>{snap.HealthPercent:F0}%</color>");

            if (snap.IsBionic && snap.HasOxygenTank)
            {
                var oc = snap.OxygenTankPercent < 30f ? ColorUtil.ToHtml(ColorUtil.Blue) : ColorUtil.ToHtml(ColorUtil.Green);
                sb.AppendLine($"{DSB.UI.TOOLTIP_OXYGEN_TANK} <color=#{oc}>{snap.OxygenTankPercent:F0}%</color>");
            }
            else
            {
                var bc = snap.BreathPercent < 30f ? ColorUtil.ToHtml(ColorUtil.Blue) : ColorUtil.ToHtml(ColorUtil.Green);
                string breath = GameCompatibility.UsesIntegerBreathDisplay && snap.HasBreath
                    ? $"{snap.BreathAmount:F0}"
                    : $"{snap.BreathPercent:F0}%";
                sb.AppendLine($"{DSB.UI.TOOLTIP_BREATH} <color=#{bc}>{breath}</color>");
            }

            float tempC = snap.BodyTemperature - 273.15f;
            float dev = Mathf.Abs(tempC - 36.85f);
            var tc = dev < 1.5f ? ColorUtil.ToHtml(ColorUtil.Green)
                   : dev < 3.5f ? ColorUtil.ToHtml(ColorUtil.Gold)
                   : dev < 5.5f ? ColorUtil.ToHtml(ColorUtil.Orange)
                   : ColorUtil.ToHtml(ColorUtil.Red);
            string bodyTemp = GameUtil.GetFormattedTemperature(
                snap.BodyTemperature,
                GameUtil.TimeSlice.None,
                GameUtil.TemperatureInterpretation.Absolute,
                true,
                false);
            sb.AppendLine($"{DSB.UI.TOOLTIP_BODYTEMP} <color=#{tc}>{bodyTemp}</color>");

            if (snap.HasStamina)
            {
                var stc = snap.StaminaPercent >= 60f ? ColorUtil.ToHtml(ColorUtil.Green)
                        : snap.StaminaPercent >= 40f ? ColorUtil.ToHtml(ColorUtil.Gold)
                        : snap.StaminaPercent >= 20f ? ColorUtil.ToHtml(ColorUtil.Orange)
                        : ColorUtil.ToHtml(ColorUtil.Red);
                sb.AppendLine($"{DSB.UI.TOOLTIP_STAMINA} <color=#{stc}>{snap.StaminaPercent:F0}%</color>");
            }

            // Calories / Battery (conditional)
            if (snap.IsBionic)
            {
                var batc = snap.BatteryPercent >= 60f ? ColorUtil.ToHtml(ColorUtil.Green)
                         : snap.BatteryPercent >= 40f ? ColorUtil.ToHtml(ColorUtil.Gold)
                         : snap.BatteryPercent >= 20f ? ColorUtil.ToHtml(ColorUtil.Orange)
                         : ColorUtil.ToHtml(ColorUtil.Red);
                string batteryText = $"{snap.BatteryPercent:F0}% ({snap.ChargedElectrobankCount}/{snap.ElectrobankCapacity})";
                sb.AppendLine($"{DSB.UI.TOOLTIP_BATTERY} <color=#{batc}>{batteryText}</color>");
            }
            else
            {
                var cc = snap.CaloriesPercent >= 60f ? ColorUtil.ToHtml(ColorUtil.Green)
                       : snap.CaloriesPercent >= 40f ? ColorUtil.ToHtml(ColorUtil.Gold)
                       : snap.CaloriesPercent >= 20f ? ColorUtil.ToHtml(ColorUtil.Orange)
                       : ColorUtil.ToHtml(ColorUtil.Red);
                sb.AppendLine($"{DSB.UI.TOOLTIP_CALORIES} <color=#{cc}>{snap.CaloriesPercent:F0}%</color>");
            }

            // Bladder / Gunk + Gear Oil (conditional)
            if (snap.IsBionic)
            {
                var gc = snap.GunkPercent < 50f  ? ColorUtil.ToHtml(ColorUtil.Green)
                       : snap.GunkPercent < 80f  ? ColorUtil.ToHtml(ColorUtil.Gold)
                       : snap.GunkPercent < 100f ? ColorUtil.ToHtml(ColorUtil.Orange)
                       : ColorUtil.ToHtml(ColorUtil.Red);
                sb.AppendLine($"{DSB.UI.TOOLTIP_GUNK} <color=#{gc}>{snap.GunkPercent:F0}%</color>");

                var oc = snap.GearOilPercent > 20f ? ColorUtil.ToHtml(ColorUtil.Green)
                       : snap.GearOilPercent > 0f  ? ColorUtil.ToHtml(ColorUtil.Yellow)
                       : ColorUtil.ToHtml(ColorUtil.Red);
                sb.AppendLine($"{DSB.UI.TOOLTIP_GEAR_OIL} <color=#{oc}>{snap.GearOilPercent:F0}%</color>");
            }
            else
            {
                var blc = snap.BladderPercent >= 70f ? ColorUtil.ToHtml(ColorUtil.Yellow) : ColorUtil.ToHtml(ColorUtil.Green);
                sb.AppendLine($"{DSB.UI.TOOLTIP_BLADDER} <color=#{blc}>{snap.BladderPercent:F0}%</color>");
            }

            // Populate animated alert text slots
            int slot = 0;
            overjoyedSlot = -1;

            var order = new AlertOrder(snap.AlertMask, snap.CustomAlerts);
            int extra = 0;
            while (order.Next(out var alert, out var custom))
            {
                if (slot == MAX_ALERT_SLOTS)
                {
                    extra++;
                    continue;
                }
                string label = custom != null ? custom.DisplayName :
                    alert == AlertType.Stuck && snap.StuckReason == StuckReason.BedUnreachable
                        ? (string)DSB.ALERTS.BEDUNREACHABLE : AlertLabel(alert);
                if (!sameSubject || slot >= activeAlertCount || activeAlertTypes[slot] != alert ||
                    customSlots[slot] != custom)
                    alertTimers[slot] = 0f;

                var tmp = alertTexts[slot];
                tmp.gameObject.SetActive(true);
                StatusBarScreen.ApplyFontForText(tmp, label);
                tmp.text = label;
                tmp.color = custom?.BaseColor ?? LabelColor(alert);
                if (alert != AlertType.Overjoyed)
                    tmp.fontMaterial.SetColor(TMPro.ShaderUtilities.ID_GlowColor, tmp.color);
                activeAlertTypes[slot] = alert;
                customSlots[slot] = custom;
                if (alert == AlertType.Overjoyed) overjoyedSlot = slot;
                slot++;
            }
            overflowText.gameObject.SetActive(extra > 0);
            if (extra > 0)
            {
                string more = string.Format((string)DSB.UI.TOOLTIP_MORE_ALERTS, extra);
                StatusBarScreen.ApplyFontForText(overflowText, more);
                overflowText.text = more;
            }
            activeAlertCount = slot;

            // Deactivate unused slots
            for (int i = slot; i < MAX_ALERT_SLOTS; i++)
            {
                alertTexts[i].gameObject.SetActive(false);
                customSlots[i] = null;
            }

            // Blank line separator before alert section
            if (activeAlertCount > 0)
                sb.AppendLine();

            // Invoke external tooltip hooks
            API.Internal.AlertRegistry.InvokeTooltipHooks(
                new API.Experimental.TooltipContext(snap, sb, activeAlertCount));

            DisplayText(sb.ToString(), anchor);
        }

        internal static void ShowHeader(string text, RectTransform anchor)
        {
            if (tooltipGO == null || anchor == null || string.IsNullOrEmpty(text)) return;
            Hide();
            overflowText.gameObject.SetActive(false);
            activeAnchor = anchor;
            tooltipGO.SetActive(true);
            tooltipGO.transform.SetAsLastSibling();
            DisplayText(text, anchor);
        }

        private static void DisplayText(string tooltip, RectTransform anchor)
        {
            StatusBarScreen.ApplyFontForText(tooltipText, tooltip);
            tooltipText.text = tooltip;
            StatusBarScreen.LogTextRenderDiagnostics("Tooltip", tooltipText, tooltip);

            // Enable animation driver if any alert is active
            driverComponent.enabled = activeAlertCount > 0;

            // Position below anchor widget
            anchor.GetWorldCorners(corners);
            float cx = (corners[0].x + corners[2].x) * 0.5f;
            float bot = corners[0].y;
            tooltipRT.position = new Vector3(cx, bot - 4f, 0f);

            // Clamp to screen bounds
            LayoutRebuilder.ForceRebuildLayoutImmediate(tooltipRT);
            tooltipRT.GetWorldCorners(corners);

            Vector3 pos = tooltipRT.position;
            if (corners[0].x < 0f) pos.x -= corners[0].x;
            if (corners[2].x > Screen.width) pos.x -= (corners[2].x - Screen.width);
            if (corners[0].y < 0f) pos.y -= corners[0].y;
            if (corners[2].y > Screen.height) pos.y -= (corners[2].y - Screen.height);
            tooltipRT.position = pos;
        }

        private static void AppendEquipmentLines(DupeSnapshot snap)
        {
            if (!StatusBarOptions.Instance.ShowEquipmentInTooltip)
                return;

            if (!snap.HasEquipment)
                return;

            var valueColor = ColorUtil.ToHtml(ColorUtil.Blue);
            AppendEquipmentPartLine((string)DSB.UI.TOOLTIP_EQUIPMENT_SUIT, snap.EquippedSuitName, valueColor);
            AppendEquipmentPartLine((string)DSB.UI.TOOLTIP_EQUIPMENT_OUTFIT, snap.EquippedOutfitName, valueColor);
            AppendEquipmentPartLine((string)DSB.UI.TOOLTIP_EQUIPMENT_SHOES, snap.EquippedShoesName, valueColor);
        }

        private static void AppendEquipmentPartLine(string label, string value, string color)
        {
            if (string.IsNullOrEmpty(value))
                return;

            sb.AppendLine($"{label}: <color=#{color}>{value}</color>");
        }

        public static void Hide()
        {
            activeAnchor = null;
            activeIdentity = null;
            if (tooltipGO != null)
                tooltipGO.SetActive(false);
            if (driverComponent != null)
                driverComponent.enabled = false;
            if (alertTexts != null)
            {
                for (int i = 0; i < MAX_ALERT_SLOTS; i++)
                    alertTexts[i].gameObject.SetActive(false);
            }
            activeAlertCount = 0;
            overjoyedSlot = -1;
        }

        public static void Cleanup()
        {
            Hide();
            if (alertTexts != null)
            {
                for (int i = 0; i < MAX_ALERT_SLOTS; i++)
                {
                    if (alertTexts[i] != null)
                        Object.Destroy(alertTexts[i].gameObject);
                }
                alertTexts = null;
            }
            if (tooltipGO != null)
                Object.Destroy(tooltipGO);
            tooltipGO = null;
            tooltipText = null;
            tooltipRT = null;
            driverComponent = null;
            activeAlertTypes = null;
            customSlots = null;
            overflowText = null;
            alertTimers = null;
        }

        internal static void Refresh(DupeSnapshot snap, RectTransform anchor)
        {
            if (tooltipGO != null && tooltipGO.activeSelf && activeAnchor == anchor)
                Show(snap, anchor);
        }

        internal static void HideFor(RectTransform anchor)
        {
            if (activeAnchor == anchor) Hide();
        }

        internal static void AnimateTexts()
        {
            if (activeAlertCount == 0 || alertTexts == null) return;

            float dt = Time.unscaledDeltaTime;
            rainbowHue = (rainbowHue + dt * 0.5f) % 1f;
            rainbowPulse += dt * 5f;

            for (int slot = 0; slot < activeAlertCount; slot++)
            {
                alertTimers[slot] += dt;
                var tmp = alertTexts[slot];

                var custom = customSlots[slot];
                if (custom != null)
                {
                    // Keep the label fully legible and pulse its glow in sync with the badge.
                    var mat = tmp.fontMaterial;
                    float pulse = AlertEffects.CustomPulse(custom, Time.unscaledTime);
                    mat.SetFloat(TMPro.ShaderUtilities.ID_GlowPower, custom.GlowIntensity * (0.4f + 0.6f * pulse));
                    continue;
                }

                if (slot == overjoyedSlot)
                    AnimateRainbowSlot(tmp);
                else
                    AnimateAlertSlot(tmp, alertTimers[slot]);
            }
        }

        private static void SafeForceMeshUpdate(TMPro.TextMeshProUGUI tmp)
        {
            if (!_forceMeshSearched)
            {
                _forceMeshSearched = true;
                // Parameterless overload exists in Unity 2020.3 TMP package
                _forceMeshUpdate = typeof(TMPro.TMP_Text).GetMethod("ForceMeshUpdate",
                    System.Type.EmptyTypes);
                if (_forceMeshUpdate == null)
                {
                    // Unity 6 built-in TMP may only have ForceMeshUpdate(bool)
                    _forceMeshUpdate = typeof(TMPro.TMP_Text).GetMethod("ForceMeshUpdate",
                        new[] { typeof(bool) });
                }
            }
            if (_forceMeshUpdate != null)
            {
                var args = _forceMeshUpdate.GetParameters().Length == 0
                    ? null
                    : new object[] { false };
                _forceMeshUpdate.Invoke(tmp, args);
            }
        }

        private static void AnimateRainbowSlot(TMPro.TextMeshProUGUI tmp)
        {
            SafeForceMeshUpdate(tmp);
            var textInfo = tmp.textInfo;
            float pulseAlpha = 0.85f + 0.15f * Mathf.Sin(rainbowPulse);
            byte alphaByte = (byte)(pulseAlpha * 255f);

            for (int i = 0; i < textInfo.characterCount; i++)
            {
                var charInfo = textInfo.characterInfo[i];
                if (!charInfo.isVisible) continue;

                float charHue = (rainbowHue + i * 0.1f) % 1f;
                Color c = Color.HSVToRGB(charHue, 1f, 1f);

                var color32 = new Color32(
                    (byte)(c.r * 255f), (byte)(c.g * 255f),
                    (byte)(c.b * 255f), alphaByte);

                int matIdx = charInfo.materialReferenceIndex;
                int vertIdx = charInfo.vertexIndex;
                var colors = textInfo.meshInfo[matIdx].colors32;
                colors[vertIdx + 0] = color32;
                colors[vertIdx + 1] = color32;
                colors[vertIdx + 2] = color32;
                colors[vertIdx + 3] = color32;
            }

            tmp.UpdateVertexData(TMPro.TMP_VertexDataUpdateFlags.Colors32);

            var mat = tmp.fontMaterial;
            Color glowColor = Color.HSVToRGB(rainbowHue, 1f, 1f);
            mat.SetColor(TMPro.ShaderUtilities.ID_GlowColor, glowColor);
            mat.SetFloat(TMPro.ShaderUtilities.ID_GlowPower,
                0.4f + 0.2f * Mathf.Sin(rainbowPulse));
        }

        private static Color LabelColor(AlertType type)
        {
            if (type == AlertType.Overjoyed) return Color.white;
            Color.RGBToHSV(AlertEffects.GetColor(type), out float h, out float s, out float v);
            return Color.HSVToRGB(h, s, Mathf.Max(v, 0.85f));
        }

        private static void AnimateAlertSlot(TMPro.TextMeshProUGUI tmp, float timer)
        {
            // Regular labels have a fixed color. Only the rainbow needs per-glyph updates.
            float glowPulse = 0.3f + 0.1f * Mathf.Sin(timer * 2f);
            tmp.fontMaterial.SetFloat(TMPro.ShaderUtilities.ID_GlowPower, glowPulse);
        }

        private static string AlertLabel(AlertType alert)
        {
            switch (alert)
            {
                case AlertType.Suffocating:   return DSB.ALERTS.SUFFOCATING;
                case AlertType.LowHP:         return DSB.ALERTS.LOWHEALTH;
                case AlertType.Scalding:      return DSB.ALERTS.SCALDING;
                case AlertType.LowBodyTemperature: return DSB.ALERTS.LOWBODYTEMP;
                case AlertType.Hypothermia:   return DSB.ALERTS.HYPOTHERMIA;
                case AlertType.Irradiated:    return DSB.ALERTS.IRRADIATED;
                case AlertType.Starving:      return DSB.ALERTS.STARVING;
                case AlertType.Overstressed:  return DSB.ALERTS.OVERSTRESSED;
                case AlertType.BladderUrgent: return DSB.ALERTS.BLADDERURGENT;
                case AlertType.Diseased:      return DSB.ALERTS.DISEASED;
                case AlertType.Overjoyed:     return DSB.ALERTS.OVERJOYED;
                case AlertType.Stuck:         return DSB.ALERTS.STUCK;
                case AlertType.Idle:          return DSB.ALERTS.IDLE;
                case AlertType.Incapacitated: return DSB.ALERTS.INCAPACITATED;
                case AlertType.LowBattery:    return DSB.ALERTS.LOWBATTERY;
                case AlertType.LowGearOil:    return DSB.ALERTS.LOWGEAROIL;
                case AlertType.GrindingGears: return DSB.ALERTS.GRINDINGGEARS;
                default: return "";
            }
        }
    }

    sealed class TooltipAnimationDriver : MonoBehaviour
    {
        void Update() { DupeTooltip.AnimateTexts(); }
    }
}
