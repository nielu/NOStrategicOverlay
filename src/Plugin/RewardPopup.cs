using System;
using System.Collections.Generic;
using HarmonyLib;
using NOStrategicOverlay.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NOStrategicOverlay
{
    /// <summary>
    /// "Task done" lines in the look of the game's reward popup, one after another. A line of its own, copied
    /// from that popup's text, so that the game's next kill message does not replace it.
    /// </summary>
    internal class RewardPopup
    {
        private const float Seconds = 5f;

        private readonly Queue<PayNotice> waiting = new Queue<PayNotice>();
        private TMP_Text line;
        private float until;
        private bool failed;
        private bool plain;

        public void Add(PayNotice notice)
        {
            waiting.Enqueue(notice);
        }

        /// <summary>For another mission or side.</summary>
        public void Clear()
        {
            waiting.Clear();
            Hide();
        }

        /// <summary>Call every frame. Waits while the game's flight screen is not up.</summary>
        public void Update(float now)
        {
            try
            {
                if (line != null && line.enabled && now >= until)
                    Hide();
                if (waiting.Count == 0 || (line != null && line.enabled))
                    return;
                if (PlayerSettings.cinematicMode)
                {
                    waiting.Clear();
                    return;
                }
                var ui = SceneSingleton<GameplayUI>.i;
                if (ui == null || ui.gameplayCanvas == null || !ui.gameplayCanvas.enabled)
                    return;
                if (line == null)
                    line = Create(ui.gameplayCanvas.transform);
                var notice = waiting.Dequeue();
                line.text = PayNotice.Text(
                    notice.Type, CommandSection.Where(notice.Name, notice.TargetId, notice.Position),
                    notice.Score, UnitConverter.ValueReading(notice.Money));
                line.enabled = true;
                until = now + Seconds;
            }
            catch (Exception e)
            {
                waiting.Clear();
                if (!failed)
                    Plugin.Log.LogWarning("No reward popup: " + e);
                failed = true;
            }
        }

        private void Hide()
        {
            // Null once the scene that held it is gone.
            if (line != null)
                line.enabled = false;
        }

        /// <summary>Below the game's line, or in the middle of the screen if that is not to be had.</summary>
        private TMP_Text Create(Transform canvas)
        {
            try
            {
                if (SceneSingleton<KillDisplay>.i == null)
                {
                    UnityEngine.Object.Instantiate(GameAssets.i.killDisplay, canvas);
                    // The game fills it at once; ours must not show what the prefab holds.
                    GameText(SceneSingleton<KillDisplay>.i).enabled = false;
                }
                var game = GameText(SceneSingleton<KillDisplay>.i);
                // Outside the game's own box: its layout would place the copy and move the game's line.
                var box = game.transform.parent;
                var copy = UnityEngine.Object.Instantiate(game, box.parent);
                var rect = copy.rectTransform;
                var element = copy.GetComponent<LayoutElement>();
                if (element == null)
                    element = copy.gameObject.AddComponent<LayoutElement>();
                element.ignoreLayout = true;
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
                rect.pivot = new Vector2(0.5f, 1f);
                // The prefab's text has no size of its own.
                rect.sizeDelta = new Vector2(900f, game.fontSize * 1.5f);
                rect.position = box.position;
                rect.anchoredPosition -= new Vector2(0f, game.fontSize * 1.5f);
                copy.alignment = TextAlignmentOptions.Center;
                copy.enabled = false;
                copy.gameObject.SetActive(true);
                return copy;
            }
            catch (Exception e)
            {
                if (!plain)
                    Plugin.Log.LogWarning("Reward popup without the game's look: " + e.Message);
                plain = true;
                var text = new GameObject("[NSO] reward").AddComponent<TextMeshProUGUI>();
                text.transform.SetParent(canvas, false);
                text.rectTransform.sizeDelta = new Vector2(900f, 40f);
                text.rectTransform.anchoredPosition = new Vector2(0f, -120f);
                text.alignment = TextAlignmentOptions.Center;
                text.fontSize = 22f;
                text.raycastTarget = false;
                return text;
            }
        }

        private static TMP_Text GameText(KillDisplay display)
        {
            return (TMP_Text)AccessTools.Field(typeof(KillDisplay), "killText").GetValue(display);
        }
    }
}
