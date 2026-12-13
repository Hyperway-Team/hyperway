using UnityEngine;

namespace Hyperway.World
{
    public readonly struct PlayerPrompt
    {
        public readonly string Text;
        public readonly string Control;
        public readonly Vector3? Position;

        public PlayerPrompt(string text, string control = null, Vector3? position = null)
        {
            Text = text;
            Control = control;
            Position = position;
        }
    }
}
