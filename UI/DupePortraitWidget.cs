using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;
using DuplicantStatusBar.Config;
using DuplicantStatusBar.Data;

namespace DuplicantStatusBar.UI
{
    public sealed class DupePortraitWidget : MonoBehaviour,
        IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        private Image borderImage;
        private Image bgFill;
        private Image healthFill;
        private TextMeshProUGUI initialText;
        private Image damageOverlay;
        private const int MAX_BADGES = 3;
        private Image[] badgeImages = new Image[MAX_BADGES];
        private TextMeshProUGUI[] badgeSymbols = new TextMeshProUGUI[MAX_BADGES];
        private readonly Image[] badgeIcons = new Image[MAX_BADGES];
        private readonly API.Experimental.AlertRegistration[] badgeCustom = new API.Experimental.AlertRegistration[MAX_BADGES];
        private int visibleBadges;
        private Image skillPointBadge;
        private TextMeshProUGUI skillPointText;
        private Image equipmentBadge;
        private int displayedSkillPoints;
        private TextMeshProUGUI nameLabel;
        private LayoutElement rootLayout;
        private LayoutElement cardLayout;
        private LayoutElement nameLayout;

        // Portrait: compositor-generated sprite displayed via Image
        private Image portraitImage;
        private int currentIdentityId;
        private string currentHat;
        private const int PORTRAIT_THRESHOLD = 20;

        // Expression state
        private ExpressionType currentExpression = ExpressionType.Neutral;
        private int currentEyeFrame;
        private int currentMouthFrame = 22;

        // Blink system
        private float blinkTimer;
        private bool isBlinking;

        private DupeSnapshot currentSnapshot;
        private int renderedSize;
        private int renderedOptions;
        private bool portraitPending;
        private bool badgesExpired;

        /// <summary>
        /// The last snapshot bound to this widget. Used for the destroy event, where the
        /// departing dupe is already absent from the tracker's snapshot list.
        /// </summary>
        internal DupeSnapshot LastSnapshot => currentSnapshot;

        private float pulseTimer;
        private bool isPulsing;
        private bool isOverjoyed;
        private float rainbowHue;
        private Image glowImage;
        private float rainbowPulse;
        private int rainbowFrameIndex = -1;
        private int rainbowFrameSize;
        private const int RAINBOW_FRAME_COUNT = 120;
        private const float RAINBOW_ANIMATION_FPS = 60f;
        private static LocText locTextTemplate;
        private static bool locTextTemplateSearched;

        private uint heldMask;
        private uint currentAlertMask;
        private float[] holdTimers = new float[(int)AlertType.LowBodyTemperature + 1]; // indexed by (int)AlertType

        private Color targetBorderColor;
        private Color targetFillColor;

        private static Sprite _circle;

        public static DupePortraitWidget Create(RectTransform parent, int size)
        {
            var go = new GameObject("DupeCard");
            go.transform.SetParent(parent, false);
            var widget = go.AddComponent<DupePortraitWidget>();
            widget.Build(size);
            return widget;
        }

        private void Build(int size)
        {
            int cardSz = size + 4;
            int totalW = size + 10;
            int totalH = size + 26;

            // Root: vertical layout (card on top, name below)
            var vlg = gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 1;
            vlg.childForceExpandWidth = false;
            vlg.childForceExpandHeight = false;
            vlg.childAlignment = TextAnchor.UpperCenter;

            rootLayout = gameObject.AddComponent<LayoutElement>();
            rootLayout.preferredWidth = totalW;
            rootLayout.preferredHeight = totalH;

            // Invisible raycast target (covers whole widget)
            var raycast = gameObject.AddComponent<Image>();
            raycast.color = Color.clear;

            // ── Card (portrait area) ──────────────────────
            var cardGO = new GameObject("Card");
            cardGO.transform.SetParent(transform, false);
            cardLayout = cardGO.AddComponent<LayoutElement>();
            cardLayout.preferredWidth = cardSz;
            cardLayout.preferredHeight = cardSz;

            // Glow layer (behind border — same rainbow sprite, larger rect, lower alpha)
            glowImage = AddImage(cardGO.transform, "Glow");
            glowImage.type = Image.Type.Simple;
            glowImage.raycastTarget = false;
            Stretch(glowImage.rectTransform, 6f);
            glowImage.gameObject.SetActive(false);

            // Border (stress-colored frame)
            borderImage = AddImage(cardGO.transform, "Border");
            borderImage.sprite = RoundedRect;
            borderImage.type = Image.Type.Sliced;
            borderImage.color = TierColor(StressTier.Calm);
            borderImage.raycastTarget = false;
            Stretch(borderImage.rectTransform);

            // Inner fill (dark, tinted with stress color)
            bgFill = AddImage(cardGO.transform, "Fill");
            bgFill.sprite = RoundedRect;
            bgFill.type = Image.Type.Sliced;
            bgFill.color = ColorUtil.CardBg;
            bgFill.raycastTarget = false;
            Stretch(bgFill.rectTransform, -4f);

            // Portrait: compositor-generated sprite via Image
            portraitImage = AddImage(cardGO.transform, "Portrait");
            portraitImage.preserveAspect = true;
            portraitImage.raycastTarget = false;
            Stretch(portraitImage.rectTransform, -4f);
            portraitImage.gameObject.SetActive(false);

            // Large initial letter (fallback when portrait too small)
            initialText = AddText(cardGO.transform, "Initial");
            initialText.fontSize = size * 0.5f;
            initialText.color = ColorUtil.TextMuted;
            initialText.alignment = TextAlignmentOptions.Center;
            initialText.fontStyle = FontStyles.Bold;
            initialText.raycastTarget = false;
            if (StatusBarScreen.GameFont != null) initialText.font = StatusBarScreen.GameFont;
            Stretch(initialText.rectTransform);

            // A narrow health track leaves the face and initials unobscured.
            damageOverlay = AddImage(cardGO.transform, "HealthTrack");
            damageOverlay.color = ColorUtil.WithAlpha(ColorUtil.DamageBase, 0.94f);
            damageOverlay.raycastTarget = false;
            var track = damageOverlay.rectTransform;
            track.anchorMin = Vector2.zero;
            track.anchorMax = new Vector2(1f, 0f);
            track.offsetMin = new Vector2(3f, 2f);
            track.offsetMax = new Vector2(-3f, 5f);
            healthFill = AddImage(track, "HealthFill");
            healthFill.raycastTarget = false;
            Stretch(healthFill.rectTransform);
            damageOverlay.gameObject.SetActive(false);

            // ── Alert badges (circular, top-right, up to MAX_BADGES) ─────────
            for (int i = 0; i < MAX_BADGES; i++)
            {
                var badge = AddImage(cardGO.transform, $"Badge{i}");
                badge.sprite = Circle;
                badge.type = Image.Type.Simple;
                badge.raycastTarget = false;
                var brt = badge.rectTransform;
                brt.anchorMin = new Vector2(1f, 1f);
                brt.anchorMax = new Vector2(1f, 1f);
                brt.pivot = new Vector2(0.5f, 0.5f);
                badge.gameObject.SetActive(false);
                badgeImages[i] = badge;

                var sym = AddText(badge.transform, "Sym");
                sym.fontSize = 7f;
                sym.color = Color.white;
                sym.alignment = TextAlignmentOptions.Center;
                sym.fontStyle = FontStyles.Bold;
                sym.raycastTarget = false;
                if (StatusBarScreen.GameFont != null) sym.font = StatusBarScreen.GameFont;
                // Limit custom symbols to a centered square inside the circle.
                sym.richText = false;
                sym.textWrappingMode = TextWrappingModes.NoWrap;
                sym.enableAutoSizing = true;
                sym.fontSizeMin = 1f;
                sym.overflowMode = TextOverflowModes.Truncate;
                var symRT = sym.rectTransform;
                symRT.anchorMin = new Vector2(0.20f, 0.20f);
                symRT.anchorMax = new Vector2(0.80f, 0.80f);
                symRT.offsetMin = symRT.offsetMax = Vector2.zero;
                badgeSymbols[i] = sym;

                var icon = AddImage(badge.transform, "AlertIcon");
                icon.raycastTarget = false;
                Stretch(icon.rectTransform);
                badgeIcons[i] = icon;
            }

            skillPointBadge = AddImage(cardGO.transform, "SkillPointBadge");
            skillPointBadge.sprite = RoundedRect;
            skillPointBadge.type = Image.Type.Sliced;
            skillPointBadge.color = ColorUtil.Hex(ColorUtil.Gold);
            skillPointBadge.raycastTarget = false;
            var sprt = skillPointBadge.rectTransform;
            sprt.anchorMin = new Vector2(0f, 0f);
            sprt.anchorMax = new Vector2(0f, 0f);
            sprt.pivot = Vector2.zero;
            skillPointBadge.gameObject.SetActive(false);

            var star = AddImage(skillPointBadge.transform, "SkillIcon");
            star.sprite = AlertIcons.Skill;
            star.color = ColorUtil.DarkBase;
            star.raycastTarget = false;
            star.preserveAspect = true;
            var starRT = star.rectTransform;
            // Center the star in the left square of the pill, independent of the count.
            const float inset = 0.158f;
            starRT.anchorMin = new Vector2(inset / BoxLayoutCalculator.SkillBadgeAspect, inset);
            starRT.anchorMax = new Vector2((1f - inset) / BoxLayoutCalculator.SkillBadgeAspect, 1f - inset);
            starRT.offsetMin = starRT.offsetMax = Vector2.zero;

            skillPointText = AddText(skillPointBadge.transform, "Count");
            skillPointText.fontSize = 7f;
            skillPointText.color = ColorUtil.DarkBase;
            skillPointText.alignment = TextAlignmentOptions.Center;
            skillPointText.fontStyle = FontStyles.Bold;
            skillPointText.raycastTarget = false;
            if (StatusBarScreen.GameFont != null) skillPointText.font = StatusBarScreen.GameFont;
            skillPointText.textWrappingMode = TextWrappingModes.NoWrap;
            var countRT = skillPointText.rectTransform;
            countRT.anchorMin = new Vector2(0.48f, 0f);
            countRT.anchorMax = new Vector2(0.96f, 1f);
            countRT.offsetMin = countRT.offsetMax = Vector2.zero;

            equipmentBadge = AddImage(cardGO.transform, "EquipmentBadge");
            equipmentBadge.sprite = Circle;
            equipmentBadge.type = Image.Type.Simple;
            equipmentBadge.color = ColorUtil.Hex(ColorUtil.Blue);
            equipmentBadge.raycastTarget = false;
            var ebrt = equipmentBadge.rectTransform;
            ebrt.anchorMin = new Vector2(1f, 0f);
            ebrt.anchorMax = new Vector2(1f, 0f);
            ebrt.pivot = new Vector2(1f, 0f);
            equipmentBadge.gameObject.SetActive(false);

            var helmet = AddImage(equipmentBadge.transform, "SuitIcon");
            helmet.sprite = AlertIcons.Suit;
            helmet.color = ColorUtil.DarkBase;
            helmet.raycastTarget = false;
            Stretch(helmet.rectTransform);

            // ── Name label (below card) ───────────────────
            nameLabel = AddLocText(transform, "Name");
            nameLabel.fontSize = 12;
            nameLabel.color = ColorUtil.TextPrimary;
            if (StatusBarScreen.GameFont != null) nameLabel.font = StatusBarScreen.GameFont;
            nameLabel.alignment = TextAlignmentOptions.Center;
            nameLabel.verticalAlignment = VerticalAlignmentOptions.Middle;
            nameLabel.textWrappingMode = TextWrappingModes.NoWrap;
            nameLabel.overflowMode = TextOverflowModes.Truncate;
            nameLabel.raycastTarget = false;
            nameLayout = nameLabel.gameObject.GetComponent<LayoutElement>()
                ?? nameLabel.gameObject.AddComponent<LayoutElement>();
            nameLayout.preferredWidth = totalW;
            nameLayout.preferredHeight = 20;
        }

        public void SetSnapshot(DupeSnapshot snapshot, int size)
        {
            // A poll must always replace the data and refresh the hovered tooltip.
            // Rebind Unity controls only when an input to their appearance changed.
            var options = StatusBarOptions.Instance;
            int flags = ((int)options.DisplayMode << 4) | (options.EnableExpressions ? 1 : 0)
                | (options.ShowSkillPointBadges ? 2 : 0) | (options.ShowSuitEquipmentBadge ? 4 : 0)
                | (options.AlertOverjoyed ? 8 : 0);
            bool occupantChanged = currentSnapshot.Identity != snapshot.Identity;
            if (!occupantChanged && !portraitPending && !badgesExpired &&
                renderedSize == size && renderedOptions == flags &&
                currentSnapshot.AlertMask == snapshot.AlertMask &&
                currentSnapshot.CustomAlerts == null && snapshot.CustomAlerts == null &&
                currentSnapshot.Tier == snapshot.Tier && currentSnapshot.IsOverjoyed == snapshot.IsOverjoyed &&
                currentSnapshot.HealthPercent == snapshot.HealthPercent &&
                currentSnapshot.AvailableSkillPoints == snapshot.AvailableSkillPoints &&
                currentSnapshot.HasEquippedSuit == snapshot.HasEquippedSuit &&
                currentSnapshot.Name == snapshot.Name && currentSnapshot.Hat == snapshot.Hat)
            {
                currentSnapshot = snapshot;
                DupeTooltip.Refresh(snapshot, transform as RectTransform);
                return;
            }
            renderedSize = size;
            renderedOptions = flags;
            portraitPending = badgesExpired = false;
            if (occupantChanged)
            {
                // Widgets are reused by sorted slot, but hysteresis belongs to a dupe.
                heldMask = currentAlertMask = 0;
                Array.Clear(holdTimers, 0, holdTimers.Length);
                pulseTimer = rainbowHue = rainbowPulse = 0f;
                isBlinking = false;
                blinkTimer = UnityEngine.Random.Range(2f, 6f);
                rainbowFrameIndex = -1;
                rainbowFrameSize = 0;
                borderImage.sprite = RoundedRect;
                borderImage.type = Image.Type.Sliced;
                SetActiveIfChanged(glowImage.gameObject, false);
            }
            currentSnapshot = snapshot;

            int cardSz = size + 4;
            int totalW = size + 10;
            int totalH = size + 26;

            // Show portrait or initials based on card size
            bool usePortrait = StatusBarOptions.Instance.DisplayMode == DisplayMode.Portraits
                && size >= PORTRAIT_THRESHOLD && snapshot.Identity != null;

            if (usePortrait)
            {
                int id = snapshot.Identity.GetInstanceID();
                string hat = snapshot.Hat ?? "";

                // Resolve expression → eye/mouth frame indices + transforms
                ExpressionType expr = ExpressionType.Neutral;
                var frames = new ExpressionResolver.ExpressionFrames();
                if (StatusBarOptions.Instance.EnableExpressions)
                {
                    expr = ExpressionResolver.Resolve(snapshot.HighestAlert, snapshot.Tier);
                    frames = ExpressionResolver.GetFrames(expr);
                }

                bool identityChanged = id != currentIdentityId || hat != currentHat;
                bool expressionChanged = expr != currentExpression;

                if (identityChanged || expressionChanged)
                {
                    if (!TryApplyCachedPortrait(snapshot.Identity, frames, id, hat, expr))
                    {
                        portraitPending = true;
                        if (identityChanged)
                            DestroyPortraitSprite();
                        isBlinking = false;
                    }
                }

                // Initialize blink timer per-widget (staggered)
                if (identityChanged)
                    blinkTimer = UnityEngine.Random.Range(2f, 6f);
                if (identityChanged || expressionChanged)
                    PortraitCompositor.QueuePortraitAnimationWarmup(snapshot.Identity, frames);

                if (portraitImage.sprite != null)
                {
                    SetActiveIfChanged(portraitImage.gameObject, true);
                    SetActiveIfChanged(initialText.gameObject, false);
                }
                else
                {
                    SetActiveIfChanged(portraitImage.gameObject, false);
                    SetActiveIfChanged(initialText.gameObject, true);
                    SetInitials(snapshot, size);
                }
            }
            else
            {
                SetActiveIfChanged(portraitImage.gameObject, false);
                SetActiveIfChanged(initialText.gameObject, true);
                SetInitials(snapshot, size);
            }

            // Name below card
            var displayName = snapshot.Name ?? "???";
            StatusBarScreen.ApplyFontForText(nameLabel, displayName);
            if (nameLabel.text != displayName)
                nameLabel.text = displayName;
            StatusBarScreen.LogTextRenderDiagnostics("PortraitName", nameLabel, displayName);

            // Overjoyed → rainbow border (set here, applied in Update; gated by option)
            isOverjoyed = snapshot.IsOverjoyed && StatusBarOptions.Instance.AlertOverjoyed;

            // Border = full stress tier color (smoothed; overridden by rainbow in Update)
            var tc = TierColor(snapshot.Tier);
            targetBorderColor = tc;

            // Background = dark base blended with stress color (smoothed)
            targetFillColor = Color.Lerp(ColorUtil.DarkBase, tc, 0.30f);
            if (occupantChanged)
            {
                borderImage.color = targetBorderColor;
                bgFill.color = targetFillColor;
            }

            float hp = Mathf.Clamp01(snapshot.HealthPercent / 100f);
            bool injured = hp < 0.995f;
            SetActiveIfChanged(damageOverlay.gameObject, injured);
            if (injured)
            {
                healthFill.rectTransform.anchorMax = new Vector2(hp, 1f);
                healthFill.color = HealthColor(hp);
            }

            // Pulse on critical
            isPulsing = snapshot.Tier == StressTier.Critical
                     || snapshot.HasAlert(AlertType.LowHP)
                     || snapshot.HasAlert(AlertType.Overstressed)
                     || snapshot.HasAlert(AlertType.Incapacitated);

            // Multi-badge with per-alert hysteresis
            UpdateBadges(snapshot.AlertMask, snapshot.CustomAlerts, cardSz);
            UpdateStatusBadges(snapshot, cardSz, injured);

            // Resize
            rootLayout.preferredWidth = totalW;
            rootLayout.preferredHeight = totalH;
            cardLayout.preferredWidth = cardSz;
            cardLayout.preferredHeight = cardSz;
            nameLayout.preferredWidth = totalW;

            // Scale & position badges
            if (visibleBadges > 0)
            {
                float diameter = BoxLayoutCalculator.BadgeDiameter(cardSz, visibleBadges, out float gap);
                float right = Mathf.Min(2f, diameter * 0.2f) - diameter * 0.5f;
                for (int i = 0; i < visibleBadges; i++)
                {
                    var brt = badgeImages[i].rectTransform;
                    brt.sizeDelta = new Vector2(diameter, diameter);
                    brt.anchoredPosition = new Vector2(right - i * (diameter + gap), -0.2f * diameter);
                    badgeSymbols[i].fontSizeMax = diameter * 0.60f;
                }
            }
            DupeTooltip.Refresh(snapshot, transform as RectTransform);
        }

        private void UpdateStatusBadges(DupeSnapshot snapshot, int cardSz, bool injured)
        {
            var options = StatusBarOptions.Instance;
            int points = snapshot.AvailableSkillPoints;
            bool showPoints = options.ShowSkillPointBadges && points > 0 &&
                cardSz >= (visibleBadges > 0 ? 32 : 26);
            bool showSuit = options.ShowSuitEquipmentBadge && snapshot.HasEquippedSuit && cardSz >= 26;
            SetActiveIfChanged(skillPointBadge.gameObject, showPoints);
            SetActiveIfChanged(equipmentBadge.gameObject, showSuit);
            if (!showPoints && !showSuit) return;

            float height = BoxLayoutCalculator.StatusBadgeHeight(cardSz, showPoints && showSuit);
            float bottom = injured ? 6f : 1f; // Health strip occupies y = 2..5.
            if (showSuit)
            {
                var suit = equipmentBadge.rectTransform;
                suit.sizeDelta = new Vector2(height, height);
                suit.anchoredPosition = new Vector2(-1f, bottom);
            }
            if (!showPoints) return;

            var skill = skillPointBadge.rectTransform;
            skill.sizeDelta = new Vector2(height * BoxLayoutCalculator.SkillBadgeAspect, height);
            skill.anchoredPosition = new Vector2(1f, bottom);
            int count = Mathf.Min(100, points);
            if (count != displayedSkillPoints)
            {
                skillPointText.text = count == 100 ? "99+" : count.ToString();
                displayedSkillPoints = count;
            }
            float fontScale = count < 10 ? 0.68f : count < 100 ? 0.58f : 0.42f;
            skillPointText.fontSize = Mathf.Max(count < 100 ? 6f : 4.5f, height * fontScale);
        }

        private void DestroyPortraitSprite()
        {
            // Portrait sprites are shared cache entries owned by PortraitCompositor.
            portraitImage.sprite = null;
        }

        private bool TryApplyCachedPortrait(
            MinionIdentity identity,
            ExpressionResolver.ExpressionFrames frames,
            int id,
            string hat,
            ExpressionType expr)
        {
            if (!PortraitCompositor.TryGetCachedPortrait(identity, frames, out var cachedPortrait))
                return false;

            ApplyPortraitSprite(cachedPortrait, id, hat, expr, frames);
            return true;
        }

        private void ApplyPortraitSprite(
            Sprite cachedPortrait,
            int id,
            string hat,
            ExpressionType expr,
            ExpressionResolver.ExpressionFrames frames)
        {
            portraitImage.sprite = cachedPortrait;
            currentIdentityId = id;
            currentHat = hat;
            currentExpression = expr;
            currentEyeFrame = frames.EyeFrame;
            currentMouthFrame = frames.MouthFrame;
            isBlinking = false;
        }

        private void SetInitials(DupeSnapshot snapshot, int size)
        {
            var initials = !string.IsNullOrEmpty(snapshot.Name)
                ? snapshot.Name.Substring(0, Math.Min(2, snapshot.Name.Length))
                : "?";
            StatusBarScreen.ApplyFontForText(initialText, initials);
            if (initialText.text != initials)
                initialText.text = initials;
            initialText.fontSize = size * 0.5f;
        }

        private void RecomposeWithEyes(int eyeFrame)
        {
            if (currentSnapshot.Identity == null) return;
            // Build frames struct with overridden eye frame, keeping current transforms
            var frames = ExpressionResolver.GetFrames(currentExpression);
            frames.EyeFrame = eyeFrame;
            if (PortraitCompositor.TryGetCachedPortrait(currentSnapshot.Identity, frames, out var cachedPortrait))
                portraitImage.sprite = cachedPortrait;
            else
                PortraitCompositor.QueuePortraitAnimationWarmup(currentSnapshot.Identity, frames);
        }

        private void OnDestroy()
        {
            DupeTooltip.HideFor(transform as RectTransform);
            DestroyPortraitSprite();
        }

        private void OnDisable()
        {
            DupeTooltip.HideFor(transform as RectTransform);
        }

        private static void SetActiveIfChanged(GameObject go, bool active)
        {
            if (go != null && go.activeSelf != active)
                go.SetActive(active);
        }

        private void ApplyRainbowBorder(int size)
        {
            int safeSize = Mathf.Max(4, size);
            int cacheSize = StatusBarScreen.Instance != null
                && StatusBarScreen.Instance.isDraggingResize
                && rainbowFrameSize > 0
                    ? rainbowFrameSize
                    : safeSize;
            int frameIndex = RainbowBorderCache.GetFrameIndex(rainbowHue);
            if (rainbowFrameIndex == frameIndex
                && rainbowFrameSize == cacheSize
                && borderImage.sprite != null
                && borderImage.type == Image.Type.Simple)
            {
                return;
            }

            Sprite sprite = RainbowBorderCache.GetSprite(cacheSize, frameIndex);
            borderImage.sprite = sprite;
            borderImage.type = Image.Type.Simple;
            glowImage.sprite = sprite;
            SetActiveIfChanged(glowImage.gameObject, true);
            rainbowFrameIndex = frameIndex;
            rainbowFrameSize = cacheSize;
        }

        private void UpdateBadges(uint activeMask,
            System.Collections.Generic.Dictionary<string, bool> customAlerts, int cardSize)
        {
            currentAlertMask = activeMask;

            // Set bits and reset hold timers for active alerts
            foreach (var a in DupeSnapshot.AlertPriority)
            {
                int bit = 1 << (int)a;
                if ((activeMask & bit) != 0)
                {
                    heldMask |= (uint)bit;
                    holdTimers[(int)a] = HoldTime(a);
                }
            }

            int limit = BoxLayoutCalculator.BadgeLimit(cardSize);
            visibleBadges = 0;
            var order = new AlertOrder(activeMask, customAlerts);
            while (visibleBadges < limit && order.Next(out var type, out var registration))
            {
                if (type != AlertType.Overjoyed)
                    SetBadge(visibleBadges++, type, registration);
            }

            // A briefly retained badge must never displace a live warning.
            uint lingering = heldMask & ~activeMask;
            if (lingering != 0)
                foreach (var type in DupeSnapshot.AlertPriority)
                {
                    if (visibleBadges >= limit) break;
                    if (type != AlertType.Overjoyed && (lingering & (1u << (int)type)) != 0 && holdTimers[(int)type] > 0)
                        SetBadge(visibleBadges++, type, null);
                }

            for (int i = visibleBadges; i < MAX_BADGES; i++)
            {
                badgeCustom[i] = null;
                SetActiveIfChanged(badgeImages[i].gameObject, false);
            }
        }

        private void SetBadge(int slot, AlertType type, API.Experimental.AlertRegistration registration)
        {
            var color = registration?.BaseColor ?? AlertColor(type);
            var sprite = registration == null ? AlertIcons.Get(type) : null;
            var icon = badgeIcons[slot];
            var symbol = badgeSymbols[slot];
            badgeCustom[slot] = registration;
            SetActiveIfChanged(badgeImages[slot].gameObject, true);
            badgeImages[slot].color = color;
            SetActiveIfChanged(icon.gameObject, sprite != null);
            SetActiveIfChanged(symbol.gameObject, sprite == null);
            icon.sprite = sprite;
            icon.color = color.grayscale > 0.56f ? ColorUtil.DarkBase : Color.white;
            symbol.text = registration?.BadgeSymbol ?? (sprite == null ? "!" : "");
            symbol.color = icon.color;
        }

        private static float HoldTime(AlertType alert)
        {
            switch (alert)
            {
                case AlertType.Suffocating:
                case AlertType.LowHP:
                case AlertType.Incapacitated:
                    return 0f;
                case AlertType.Overjoyed:
                    return 1f;
                default:
                    return 3f;
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            float t = 1f - Mathf.Exp(-dt / 0.3f);

            if (isOverjoyed)
            {
                rainbowHue = (rainbowHue + dt * (RAINBOW_ANIMATION_FPS / RAINBOW_FRAME_COUNT)) % 1f;
                rainbowPulse += dt * 5f;
                ApplyRainbowBorder((int)cardLayout.preferredWidth);

                float pulse = 0.85f + 0.15f * Mathf.Sin(rainbowPulse);
                borderImage.color = new Color(1f, 1f, 1f, pulse);

                float glowAlpha = 0.2f + 0.25f * Mathf.Sin(rainbowPulse);
                glowImage.color = new Color(1f, 1f, 1f, glowAlpha);
            }
            else
            {
                // Leaving overjoyed → restore sliced RoundedRect
                if (borderImage.sprite != RoundedRect)
                {
                    borderImage.sprite = RoundedRect;
                    borderImage.type = Image.Type.Sliced;
                    SetActiveIfChanged(glowImage.gameObject, false);
                    rainbowFrameIndex = -1;
                    rainbowFrameSize = 0;
                }

                var lerpedBorder = Color.Lerp(borderImage.color, targetBorderColor, t);
                float borderAlpha = isPulsing
                    ? 0.6f + 0.4f * Mathf.Sin(pulseTimer)
                    : Mathf.Lerp(borderImage.color.a, targetBorderColor.a, t);
                borderImage.color = new Color(lerpedBorder.r, lerpedBorder.g, lerpedBorder.b, borderAlpha);
            }

            bgFill.color = Color.Lerp(bgFill.color, targetFillColor, t);

            if (isPulsing)
                pulseTimer = (pulseTimer + dt * 3f) % (2f * Mathf.PI);

            for (int i = 0; i < visibleBadges; i++)
            {
                var alert = badgeCustom[i];
                if (alert == null) continue;
                float pulse = AlertEffects.CustomPulse(alert, Time.unscaledTime);
                var color = Color.Lerp(alert.BaseColor, Color.white, 0.32f * pulse * alert.GlowIntensity);
                color.a = alert.BaseColor.a * (0.75f + 0.25f * pulse);
                badgeImages[i].color = color;
            }

            // Per-alert hold timer decay (only for held-but-no-longer-active alerts)
            uint expiredBits = heldMask & ~currentAlertMask;
            if (expiredBits != 0)
            {
                foreach (var a in DupeSnapshot.AlertPriority)
                {
                    int bit = 1 << (int)a;
                    if ((expiredBits & bit) == 0) continue;
                    holdTimers[(int)a] -= dt;
                    if (holdTimers[(int)a] <= 0f)
                    {
                        heldMask &= (uint)~bit;
                        badgesExpired = true;
                    }
                }
            }

            // Blink system: randomized per-dupe, only when portrait is visible
            if (StatusBarOptions.Instance.EnableExpressions
                && portraitImage.gameObject.activeSelf
                && currentSnapshot.Identity != null)
            {
                int bf = ExpressionResolver.GetBlinkFrame();
                if (bf >= 0 && bf != currentEyeFrame)
                {
                    blinkTimer -= dt;
                    if (blinkTimer <= 0f)
                    {
                        if (!isBlinking)
                        {
                            isBlinking = true;
                            blinkTimer = 0.15f;
                            RecomposeWithEyes(bf);
                        }
                        else
                        {
                            isBlinking = false;
                            blinkTimer = UnityEngine.Random.Range(3f, 8f);
                            RecomposeWithEyes(currentEyeFrame);
                        }
                    }
                }
            }
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (currentSnapshot.Selectable == null) return;
            if (currentSnapshot.Selectable.gameObject == null) return;

            SelectTool.Instance.Select(currentSnapshot.Selectable);
            var pos = currentSnapshot.Selectable.transform.position;
            CameraController.Instance?.SetTargetPos(pos, 8f, true);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            DupeTooltip.Show(currentSnapshot, transform as RectTransform);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            DupeTooltip.HideFor(transform as RectTransform);
        }

        // ── Colors ──────────────────────────────────────

        public static Color TierColor(StressTier tier)
        {
            switch (tier)
            {
                case StressTier.Calm:     return ColorUtil.Hex(ColorUtil.Green);
                case StressTier.Mild:     return ColorUtil.Hex(ColorUtil.Lime);
                case StressTier.Stressed: return ColorUtil.Hex(ColorUtil.Amber);
                case StressTier.High:     return ColorUtil.Hex(ColorUtil.Orange);
                case StressTier.Critical: return ColorUtil.Hex(ColorUtil.Red);
                default: return Color.gray;
            }
        }

        public static Color AlertColor(AlertType alert) => AlertEffects.GetColor(alert);

        private static Color HealthColor(float hp)
        {
            // 3-segment gradient: green → yellow → orange → red
            // Alpha increases as health drops (0.75 → 0.90)
            if (hp > 0.6f)
                return Color.Lerp(ColorUtil.HealthYellow, ColorUtil.HealthGreen, (hp - 0.6f) / 0.4f);
            if (hp > 0.3f)
                return Color.Lerp(ColorUtil.HealthOrange, ColorUtil.HealthYellow, (hp - 0.3f) / 0.3f);
            return Color.Lerp(ColorUtil.HealthRed, ColorUtil.HealthOrange, hp / 0.3f);
        }

        // ── Sprites ─────────────────────────────────────

        private static Sprite Circle
        {
            get
            {
                if (_circle == null) _circle = MakeCircle(64);
                return _circle;
            }
        }

        private static Sprite _roundedRect;
        internal static Sprite RoundedRect
        {
            get
            {
                if (_roundedRect == null) _roundedRect = MakeRoundedRect(32, 8);
                return _roundedRect;
            }
        }

        internal static Sprite MakeRoundedRect(int size, int radius)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = 0f, dy = 0f;
                    if (x < radius) dx = radius - x - 0.5f;
                    else if (x >= size - radius) dx = x - (size - radius) + 0.5f;
                    if (y < radius) dy = radius - y - 0.5f;
                    else if (y >= size - radius) dy = y - (size - radius) + 0.5f;

                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    byte a = (dx > 0f && dy > 0f)
                        ? (byte)(Mathf.Clamp01(radius - dist + 0.5f) * 255)
                        : (byte)255;
                    pixels[y * size + x] = new Color32(255, 255, 255, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply();
            return Sprite.Create(tex,
                new Rect(0, 0, size, size),
                new Vector2(0.5f, 0.5f),
                100f, 0, SpriteMeshType.FullRect,
                new Vector4(radius, radius, radius, radius));
        }

        private static Sprite MakeCircle(int sz)
        {
            var tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            var pixels = new Color32[sz * sz];
            float c = sz * 0.5f, r = c - 1f;
            for (int y = 0; y < sz; y++)
                for (int x = 0; x < sz; x++)
                {
                    float d = Vector2.Distance(
                        new Vector2(x + 0.5f, y + 0.5f), new Vector2(c, c));
                    byte a = (byte)(Mathf.Clamp01(r - d + 0.5f) * 255);
                    pixels[y * sz + x] = new Color32(255, 255, 255, a);
                }
            tex.SetPixels32(pixels);
            tex.Apply();
            return Sprite.Create(tex,
                new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f));
        }

        // ── Helpers ─────────────────────────────────────

        private static Image AddImage(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.AddComponent<Image>();
        }

        private static TextMeshProUGUI AddText(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.AddComponent<TextMeshProUGUI>();
        }

        private static TextMeshProUGUI AddLocText(Transform parent, string name)
        {
            var template = FindLocTextTemplate();
            if (template != null)
            {
                var clone = Util.KInstantiateUI(template.gameObject,
                    parent != null ? parent.gameObject : null, false);
                if (clone != null)
                {
                    clone.name = name;
                    var clonedText = clone.GetComponent<LocText>();
                    if (clonedText != null)
                    {
                        ConfigureDynamicLocText(clonedText);
                        clone.SetActive(true);
                        return clonedText;
                    }
                    Destroy(clone);
                }
            }

            var go = new GameObject(name);
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<LocText>();
            ConfigureDynamicLocText(text);
            go.SetActive(true);
            return text;
        }

        private static void ConfigureDynamicLocText(LocText text)
        {
            if (text == null)
                return;

            text.key = "";
            text.allowOverride = true;
            text.staticLayout = true;
            text.AllowLinks = false;
            text.raycastTarget = false;
            text.text = "";
            var rt = text.rectTransform;
            if (rt != null)
            {
                rt.localScale = Vector3.one;
                rt.anchoredPosition3D = Vector3.zero;
                rt.sizeDelta = Vector2.zero;
            }
        }

        private static LocText FindLocTextTemplate()
        {
            if (locTextTemplateSearched)
                return locTextTemplate;

            locTextTemplateSearched = true;
            var labels = Resources.FindObjectsOfTypeAll<LocText>();
            if (labels == null || labels.Length == 0)
                return null;

            for (int i = 0; i < labels.Length; i++)
            {
                var label = labels[i];
                if (IsUsableLocTextTemplate(label))
                {
                    locTextTemplate = label;
                    return locTextTemplate;
                }
            }

            return null;
        }

        private static bool IsUsableLocTextTemplate(LocText label)
        {
            if (label == null || label.gameObject == null)
                return false;
            if (label.GetComponentInParent<DupePortraitWidget>() != null)
                return false;
            if (HasParentNamed(label.transform, "DSB_Canvas"))
                return false;
            if (label.GetComponent<Button>() != null)
                return false;
            return label.GetComponent<RectTransform>() != null;
        }

        private static bool HasParentNamed(Transform transform, string name)
        {
            var current = transform;
            while (current != null)
            {
                if (current.name == name)
                    return true;
                current = current.parent;
            }
            return false;
        }

        /// <summary>Stretch to fill parent. Positive = grow beyond parent, negative = shrink inward.</summary>
        private static void Stretch(RectTransform rt, float expand = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            float half = expand * 0.5f;
            rt.offsetMin = new Vector2(-half, -half);
            rt.offsetMax = new Vector2(half, half);
        }
    }
}
