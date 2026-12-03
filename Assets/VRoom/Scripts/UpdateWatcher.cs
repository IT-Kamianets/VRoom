using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace VRoom
{
    /// <summary>
    /// While the game runs it checks GitHub for a newer release every few minutes. When one is published, a small notice
    /// counts down and then installs it by itself (saving the open project first), so the installed game always follows
    /// the newest build. "Пізніше" postpones it for ten minutes.
    /// </summary>
    public class UpdateWatcher : MonoBehaviour
    {
        const float CheckEvery = 300f;
        const float Countdown = 30f;
        const float Snooze = 600f;

        static UpdateWatcher _instance;

        TMP_FontAsset _font;
        Action _beforeInstall;
        float _nextCheck;
        bool _checking, _installing;
        AppUpdater.Info _info;
        float _deadline;
        GameObject _banner;
        TMP_Text _text;

        public static void Begin(TMP_FontAsset font, Action beforeInstall)
        {
            if (Application.isEditor) return;   // the editor always runs the project itself
            if (_instance != null) { _instance._beforeInstall = beforeInstall; return; }
            var go = new GameObject("UpdateWatcher");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<UpdateWatcher>();
            _instance._font = font;
            _instance._beforeInstall = beforeInstall;
            _instance._nextCheck = Time.unscaledTime + 20f;
        }

        void Update()
        {
            if (_installing) return;
            if (_info == null)
            {
                if (!_checking && Time.unscaledTime >= _nextCheck) Check();
                return;
            }

            if (_banner == null) return;
            var left = _deadline - Time.unscaledTime;
            _text.text = "Вийшла нова версія VRoom " + _info.Version + ". Автоматичне оновлення через " + Mathf.CeilToInt(Mathf.Max(0f, left)) + " с. Проєкт буде збережено.";
            if (left <= 0f) Install();
        }

        async void Check()
        {
            _checking = true;
            var info = await AppUpdater.CheckAsync();
            _checking = false;
            _nextCheck = Time.unscaledTime + CheckEvery;
            if (info == null) return;
            _info = info;
            _deadline = Time.unscaledTime + Countdown;
            BuildBanner();
        }

        async void Install()
        {
            _installing = true;
            try { _beforeInstall?.Invoke(); } catch (Exception) { }
            var info = _info;
            var error = await AppUpdater.InstallAsync(info, p => { if (_text != null) _text.text = "Завантажуємо оновлення… " + Mathf.RoundToInt(p * 100f) + "%"; });
            if (error != null)
            {
                if (_text != null) _text.text = error;
                _installing = false;
                Postpone();
            }
        }

        void Postpone()
        {
            if (_banner != null) Destroy(_banner);
            _banner = null;
            _info = null;
            _nextCheck = Time.unscaledTime + Snooze;
        }

        void BuildBanner()
        {
            var canvasGo = new GameObject("Update Banner", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            _banner = canvasGo;
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 300;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var card = Rect("Card", canvasGo.transform);
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0f);
            card.anchoredPosition = new Vector2(0f, 130f);
            card.sizeDelta = new Vector2(900f, 190f);
            card.gameObject.AddComponent<Image>().color = new Color(0.082f, 0.078f, 0.133f, 0.98f);

            _text = Label(card, "", 26f, new Color(0.95f, 0.945f, 1f), new Vector2(30f, -24f), new Vector2(840f, 80f), TextAlignmentOptions.TopLeft);
            MakeButton(card, "Оновити зараз", new Vector2(30f, -120f), new Color(0.573f, 0.412f, 0.937f), Color.white, Install);
            MakeButton(card, "Пізніше", new Vector2(310f, -120f), new Color(0.122f, 0.114f, 0.2f), new Color(0.95f, 0.945f, 1f), Postpone);
        }

        static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        TMP_Text Label(Transform parent, string text, float size, Color color, Vector2 pos, Vector2 dim, TextAlignmentOptions align)
        {
            var rect = Rect("Text", parent);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = pos;
            rect.sizeDelta = dim;
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _font;
            label.text = text;
            label.fontSize = size;
            label.color = color;
            label.alignment = align;
            label.raycastTarget = false;
            return label;
        }

        void MakeButton(Transform parent, string text, Vector2 pos, Color fill, Color textColor, Action click)
        {
            var rect = Rect(text, parent);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = pos;
            rect.sizeDelta = new Vector2(260f, 52f);
            var image = rect.gameObject.AddComponent<Image>();
            image.color = fill;
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = fill;
            colors.highlightedColor = Color.Lerp(fill, Color.white, 0.12f);
            colors.pressedColor = Color.Lerp(fill, Color.black, 0.25f);
            colors.selectedColor = fill;
            button.colors = colors;
            button.onClick.AddListener(() => click());
            var label = Label(rect, text, 24f, textColor, Vector2.zero, new Vector2(260f, 52f), TextAlignmentOptions.Center);
            label.fontStyle = FontStyles.Bold;
        }
    }
}
