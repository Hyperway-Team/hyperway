using UnityEngine;

namespace Hyperway.World
{
    public sealed class InteriorAssets : MonoBehaviour
    {
        public bool LayoutReview;
        public GameObject[] SceneSlices;
        public GameObject[] EpochWorlds;
        public Material FiberMaterial;
        public Texture2D BeamLight;
        public Shader WorldSky,
            WorldGround;
        public Shader TidalWater;
        public Material StationWindow;
        public GameObject Bedroom;
        public GameObject Gate;
        public GameObject GateGuardians;
        public GameObject Court;
        public GameObject[] Stages;
        public Mesh[] Reveals;
        public Mesh[] Walls;
        public Mesh[] Frontages;
    }
}
