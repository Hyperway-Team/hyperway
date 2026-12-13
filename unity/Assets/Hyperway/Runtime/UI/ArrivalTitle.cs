using UnityEngine;
using UnityEngine.UI;

namespace Hyperway.UI
{
    // The title uses its own overlay so it dissolves into the live bedroom camera.
    public sealed class ArrivalTitle : MonoBehaviour
    {
        private const float MarkSize = 148;
        private const float ContactTime = 2.35f;
        private static readonly Color Brass = new Color32(220, 168, 99, 255);
        private static readonly Color HotFoil = new Color32(255, 232, 184, 255);

        private CanvasGroup _veil;
        private CanvasGroup _bookReveal;
        private RawImage _book;
        private RawImage _foil;
        private RawImage _chineseTitle;
        private Texture2D _finishedMark;
        private float _elapsed;

        public static ArrivalTitle Create(Transform owner)
        {
            var layer = new GameObject("维途 · Arrival", typeof(RectTransform), typeof(Canvas));
            layer.transform.SetParent(owner, false);
            var canvas = layer.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 160;
            var scaler = layer.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1120, 630);
            scaler.matchWidthOrHeight = 1;
            var title = layer.AddComponent<ArrivalTitle>();
            title.Compose();
            return title;
        }

        private void Compose()
        {
            _veil = gameObject.AddComponent<CanvasGroup>();
            var field = new GameObject("Night", typeof(RectTransform), typeof(Image));
            var background = field.GetComponent<Image>();
            background.color = new Color32(12, 24, 29, 255);
            background.raycastTarget = false;
            var bounds = (RectTransform)field.transform;
            bounds.SetParent(transform, false);
            bounds.anchorMin = Vector2.zero;
            bounds.anchorMax = Vector2.one;
            bounds.offsetMin = Vector2.zero;
            bounds.offsetMax = Vector2.zero;

            var markSize = new Vector2(MarkSize, MarkSize);
            _finishedMark = Resources.Load<Texture2D>("HyperwayMark");
            _book = Artwork(transform, "HyperwayBookCover", markSize, 18, Color.white);
            _bookReveal = _book.gameObject.AddComponent<CanvasGroup>();
            _bookReveal.alpha = 0;
            _foil = Artwork(_book.transform, "HyperwayFoil", markSize, 0, Brass);
            _chineseTitle = Artwork(
                transform,
                "HyperwayTitleZh",
                new Vector2(128, 64),
                -43,
                new Color32(254, 236, 194, 255)
            );
            _chineseTitle.canvasRenderer.SetAlpha(0);
        }

        private static RawImage Artwork(
            Transform parent,
            string resource,
            Vector2 size,
            float y,
            Color tint
        )
        {
            var image = new GameObject(
                resource,
                typeof(RectTransform),
                typeof(RawImage)
            ).GetComponent<RawImage>();
            image.rectTransform.SetParent(parent, false);
            image.rectTransform.anchoredPosition = new Vector2(0, y);
            image.rectTransform.sizeDelta = size;
            image.raycastTarget = false;
            image.texture = Resources.Load<Texture2D>(resource);
            image.color = tint;
            return image;
        }

        private float Fade(float start, float duration)
        {
            return Mathf.SmoothStep(0, 1, (_elapsed - start) / duration);
        }

        private void Update()
        {
            // A long scene-loading frame should not consume the visible impression.
            _elapsed += Mathf.Min(Time.unscaledDeltaTime, .1f);
            float lowerDie = Fade(1.45f, ContactTime - 1.45f);
            float pressure = Fade(ContactTime - .14f, .14f) - Fade(ContactTime, .34f);
            float settle = Fade(2.75f, .95f);
            _bookReveal.alpha = Fade(.08f, .85f);
            float size = Mathf.Lerp(1.24f, 1, settle);
            _book.rectTransform.anchoredPosition = new Vector2(2, Mathf.Lerp(18, 80, settle));
            _book.rectTransform.localScale = new Vector3(
                size * (1 + .018f * pressure),
                size * (1 - .042f * pressure),
                1
            );

            _foil.rectTransform.anchoredPosition = new Vector2(-2, 14) * (1 - lowerDie);
            _foil.rectTransform.localScale = Vector3.one * Mathf.Lerp(1.12f, 1, lowerDie);
            Color heat = Color.Lerp(Brass, HotFoil, lowerDie);
            heat.a = Fade(1.02f, .53f) * (1 - Fade(ContactTime, .68f));
            _foil.color = heat;
            if (_elapsed >= ContactTime && _book.texture != _finishedMark)
                _book.texture = _finishedMark;

            _chineseTitle.canvasRenderer.SetAlpha(Fade(3.45f, 1.05f));
            _veil.alpha = 1 - Fade(5.65f, 1.12f);
            if (_veil.alpha <= 0 || (_elapsed > .12f && UnityEngine.Input.anyKeyDown))
                Destroy(gameObject);
        }
    }
}
