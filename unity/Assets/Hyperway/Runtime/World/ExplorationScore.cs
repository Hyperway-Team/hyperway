using UnityEngine;

namespace Hyperway.World
{
    public sealed class ExplorationScore : MonoBehaviour
    {
        private static readonly string[] Parts = { "Hearth", "Passage", "Echo" };
        private readonly AudioSource[] _sources = new AudioSource[Parts.Length];
        private InteriorJourney _journey;
        private ExplorationProfile _profile;

        public void Configure(InteriorJourney journey, ExplorationProfile profile)
        {
            _journey = journey;
            _profile = profile;
            for (int i = 0; i < Parts.Length; i++)
            {
                var source = gameObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.loop = true;
                source.spatialBlend = 0;
                source.volume = 0;
                source.clip = Resources.Load<AudioClip>("Score/" + Parts[i]);
                _sources[i] = source;
            }
            double downbeat = AudioSettings.dspTime + 0.15;
            foreach (var source in _sources)
                source.PlayScheduled(downbeat);
        }

        private void Update()
        {
            int part =
                _journey.InBedroom ? 0
                : _journey.InHistory ? 1
                : 2;
            float gain = _profile.MusicLevel * 0.25f;
            for (int i = 0; i < _sources.Length; i++)
            {
                float target = i == part ? gain : 0;
                _sources[i].volume = Mathf.MoveTowards(
                    _sources[i].volume,
                    target,
                    Time.unscaledDeltaTime * 0.55f
                );
            }
        }
    }
}
