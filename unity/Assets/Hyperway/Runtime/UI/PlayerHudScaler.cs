using UnityEngine;
using UnityEngine.UI;

namespace Hyperway.UI
{
    // Keep Chinese instructions at their authored pixel size on a small desktop window.
    public sealed class PlayerHudScaler : CanvasScaler
    {
        protected override void HandleScaleWithScreenSize()
        {
            float width = Screen.width;
            float height = Screen.height;
            float reference = Mathf.Sqrt(width * height / (1280f * 720));
            float fit = Mathf.Min(width / 720f, height / 480f);
            SetScaleFactor(Mathf.Max(.1f, Mathf.Min(fit, Mathf.Max(1, reference))));
            SetReferencePixelsPerUnit(referencePixelsPerUnit);
        }
    }
}
