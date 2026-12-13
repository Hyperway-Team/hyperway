using System;
using System.Collections.Generic;
using UnityEngine;

namespace Hyperway.World
{
    public enum TaskObjectResult
    {
        Placed,
        SuspendedAndRecovered,
        Reversed,
    }

    internal readonly struct ObservationTarget
    {
        public readonly string Part;
        public readonly Vector3 Point;

        public ObservationTarget(string part, Vector3 point)
        {
            Part = part;
            Point = point;
        }
    }

    public sealed class ExplorationTaskSet
    {
        public NodeId Node { get; }
        public string PlaceLabel { get; }
        public string EraLabel { get; }
        public string ObservationTitle { get; }
        public string Observation { get; }
        public string JourneyTitle { get; }
        public string Journey { get; }
        public string ExperimentTitle { get; }
        public string Experiment { get; }
        public Vector3 Lookout { get; }
        public Vector3 WalkTo { get; }
        public Vector3 ObjectHome { get; }
        public Vector3 ObjectTarget { get; }
        public TaskObjectResult Result { get; }
        public string ObservationId { get; }
        public string JourneyId => Node + "/walk";
        public string ExperimentId => Node + "/object";
        public string ObjectId => Node + "/cartridge";
        public bool IsTowerComparison => ObservationId == ExplorationTaskCatalog.TowerComparison;
        internal IReadOnlyList<ObservationTarget> ObservationTargets { get; }

        internal ExplorationTaskSet(
            int place,
            int era,
            string observationTitle,
            string observation,
            Vector3 lookout,
            string journeyTitle,
            string journey,
            Vector3 walkTo,
            string experimentTitle,
            string experiment,
            Vector3 objectHome,
            Vector3 objectTarget,
            TaskObjectResult result = TaskObjectResult.Placed
        )
        {
            Node = DestinationHistory.Id(place, era);
            PlaceLabel = HistoryJunction.Labels[place];
            EraLabel = DestinationHistory.Label(place, era);
            ObservationTitle = observationTitle;
            Observation = observation;
            JourneyTitle = journeyTitle;
            Journey = journey;
            ExperimentTitle = experimentTitle;
            Experiment = experiment;
            Lookout = lookout;
            WalkTo = walkTo;
            ObjectHome = objectHome;
            ObjectTarget = objectTarget;
            Result = result;
            ObservationTargets = ExplorationTaskCatalog.Targets(place, era);
            ObservationId =
                place == 0 && (era == 0 || era == 2)
                    ? ExplorationTaskCatalog.TowerComparison
                    : Node + "/look";
        }
    }

    public static class ExplorationTaskCatalog
    {
        public const string TowerComparison = "yongdingmen/tower-comparison";
        public static readonly NodeId TowerPresent = DestinationHistory.Id(0, 0);
        public static readonly NodeId TowerAbsent = DestinationHistory.Id(0, 2);
        public const int ObserveExperience = 20;
        public const int WalkExperience = 25;
        public const int ObjectExperience = 35;
        public const int ComparisonExperience = 45;

        // Witness points in the node's local coordinates, on named scene parts.
        private static readonly ObservationTarget[][] SightTargets =
        {
            new[] { T("yongdingmen.original.name-tablet", 0, 7.434f, -.168f) },
            new[]
            {
                T("yongdingmen.original.name-tablet", 0, 7.434f, -.168f),
                T("Ground and distant slopes", 0, .02f, 30f),
            },
            new[] { T("yongdingmen.interval.road-surface", 1.579f, .029f, -6.900f) },
            new[] { T("yongdingmen.reconstruction.pavilion-bay-4", -.566f, 12.977f, -3.145f) },
            new[]
            {
                T("yongdingmen.reconstruction.lower-eave", -.005f, 14.159f, -2.612f),
                T("yongdingmen.reconstruction.middle-eave", -.100f, 18.698f, -3.227f),
            },
            new[]
            {
                T("yongdingmen.reconstruction.name-tablet", 0, 7.434f, -.168f),
                T("yongdingmen.reconstruction.lower-eave", -.005f, 14.159f, -2.612f),
            },
            new[]
            {
                new ObservationTarget(
                    "station.gallery.porthole-rib.construction",
                    DestinationHistory.StationAssemblyOffset + new Vector3(-.005f, 2.012f, -.491f)
                ),
                T("station.gallery.panorama-glass", 10.6295f, 2.6006f, -18.4928f),
            },
            new[]
            {
                T("station.habitation.access-bridge", -12.973f, .492f, -10.327f),
                T("station.habitation.terraces", -11.813f, .294f, -8.354f),
            },
            new[]
            {
                T("station.gallery.channel-glazing", 2.452f, .507f, 4.007f),
                T("station.habitation.terraces", -9.977f, 3.100f, -7.792f),
            },
            new[] { T("station.service.platform-rails", -11.275f, 1.809f, -4.664f) },
            new[] { T("station.service.platform-deck", -11.80f, 1.1f, -5.6f) },
            new[] { T("station.service.platform-braces", -11.499f, .603f, -6.156f) },
            new[]
            {
                T("ruin.tide-court.east-fin", 1.414f, 1.495f, -2.490f),
                T("ruin.bridge.stair", 5.821f, .344f, -1.626f),
            },
            new[] { T("ruin.tide-court.split-bedding", 2.396f, .952f, -2.178f) },
            new[] { T("ruin.tide-court.broken-coping", 2.932f, .982f, -1.864f) },
            new[] { T("ruin.bridge.deck", 3.290f, .700f, -2.125f) },
            new[] { T("ruin.bridge.deck", 3.331f, .184f, -1.893f) },
            new[] { T("ruin.tide-court.broken-coping", 2.932f, -.468f, -1.864f) },
        };

        private const string TowerBrief = "到拆楼前和拆楼后两个时刻，走到门洞外的同一段道路。";
        private static readonly ExplorationTaskSet[] Entries =
        {
            new ExplorationTaskSet(
                0,
                0,
                "城楼原来在哪？",
                TowerBrief,
                P(0, 4.5f),
                "走进旧城门洞",
                "顺着旧铺装走到城楼门洞。",
                P(0, .2f),
                "门洞里的滤芯",
                "把道路侧的滤芯带到门洞石铺装上，松手放稳。",
                P(1.25f, 3.6f),
                P(0, .65f)
            ),
            new ExplorationTaskSet(
                0,
                1,
                "箭楼留下的空位",
                "在道路侧看保留的城楼和箭楼空出的范围。",
                P(2.15f, 6.8f),
                "穿过箭楼原址",
                "走过箭楼原址的开放路面。",
                P(0, 8.8f),
                "道路的另一侧",
                "将滤芯放到道路另一侧的平整铺面。",
                P(1.3f, 4.2f),
                P(-1.3f, 6.9f)
            ),
            new ExplorationTaskSet(
                0,
                2,
                "城楼原来在哪？",
                TowerBrief,
                P(0, 4.5f),
                "铺装尽头",
                "沿道路走过短铺装，踏上外侧延伸地面。",
                P(0, 12.2f),
                "延伸路面的落点",
                "把短铺装边的滤芯搬到道路延伸面上放稳。",
                P(1.3f, 7.4f),
                P(0, 10.6f)
            ),
            new ExplorationTaskSet(
                0,
                3,
                "城台上的复建",
                "从城台旁看裸露的楼身和层间平台。",
                P(3.0f, 7.0f),
                "复建门洞外沿",
                "从城台旁走到复建门洞外沿。",
                P(0, .95f),
                "跨过复建门洞",
                "把滤芯换到门洞另一侧的地面放稳。",
                P(1.05f, 4.1f),
                P(0, -1.3f)
            ),
            new ExplorationTaskSet(
                0,
                4,
                "未完的屋檐",
                "退到前方路口，抬头看两道已装配的屋檐和未完成的顶部。",
                P(0, 14f),
                "门楼正前方",
                "绕到门楼正前方的道路中央。",
                P(0, 4.75f),
                "门洞里的失重实验",
                "在门洞入口零重力放开滤芯，再抓回道路侧放稳。",
                P(1.15f, 4.2f),
                P(0, 2.2f),
                TaskObjectResult.SuspendedAndRecovered
            ),
            new ExplorationTaskSet(
                0,
                5,
                "现代城楼正面",
                "在道路中央看屋面和城楼匾额。",
                P(0, 7.8f),
                "穿过城楼",
                "穿过城楼门洞，走到另一侧的路面。",
                P(0, -3.4f),
                "门外的重力实验",
                "将滤芯搬到门洞外的平路，在正常重力下放稳。",
                P(1.1f, 4.3f),
                P(0, -2.8f)
            ),
            new ExplorationTaskSet(
                1,
                0,
                "弧肋与舷窗",
                "沿主步道走到全景舷窗，去侧边的平台观察弧肋和舷窗接缝。",
                P(11.9f, -14f, .48f),
                "沿舷窗步道",
                "沿主步道多走几步，到靠近舷窗的铺面。",
                P(0, 8.2f),
                "舷窗旁的滤芯",
                "把滤芯移到主步道靠舷窗的一段铺面放稳。",
                P(.75f, 4.8f),
                P(0, 7.3f)
            ),
            new ExplorationTaskSet(
                1,
                1,
                "联络桥的接合处",
                "走到桥的近端，观察联络桥与露台的接合。",
                P(-13.587f, -12.963f, .48f),
                "过桥去露台",
                "沿联络桥走到露台。",
                P(-11.992f, -8.657f, .48f),
                "把滤芯带去露台",
                "把主步道上的滤芯带过联络桥，在露台上放稳。",
                P(.75f, 4.8f),
                P(-11.992f, -8.66f, .48f)
            ),
            new ExplorationTaskSet(
                1,
                2,
                "运行中的水路",
                "在步道靠园区一侧看水路和居住设施。",
                P(1.2f, 6.4f),
                "走到居住区边缘",
                "顺主步道走到园区旁的可达边缘。",
                P(0, 8.4f),
                "滤芯向上落",
                "在滤芯旁反转重力并松手，让滤芯实际向顶侧漂升。",
                P(.75f, 4.8f),
                P(.75f, 4.8f, 2.4f),
                TaskObjectResult.Reversed
            ),
            new ExplorationTaskSet(
                1,
                3,
                "停用的检修位",
                "从主步道向检修区一侧看，辨认仍围在检修平台边的护栏。",
                P(0, 7.1f),
                "沿步道进检修区",
                "沿铺面走到检修区一侧。",
                P(0, 8.5f),
                "检修铺面的落点",
                "把滤芯放到靠检修区的铺面上。",
                P(.75f, 4.8f),
                P(0, 7.4f)
            ),
            new ExplorationTaskSet(
                1,
                4,
                "拆整后的平台",
                "到联络桥的露台一侧，辨认工作位撤去后保留的平台。",
                P(-11.992f, -8.657f, .48f),
                "平台边缘",
                "沿原步道走到仍完整的平台边。",
                P(0, 8.7f),
                "横过检修平台",
                "把滤芯从原位移到平台方向的铺面上放稳。",
                P(.75f, 4.8f),
                P(0, 7.6f)
            ),
            new ExplorationTaskSet(
                1,
                5,
                "空出的检修段",
                "沿保留步道回望空出的检修段和裸露支撑。",
                P(0, 7.1f),
                "保留下来的步道",
                "沿仍有承重的步道向外侧走。",
                P(0, 9),
                "外侧铺面的滤芯",
                "把滤芯带到外侧仍有承重的铺面。",
                P(.75f, 4.8f),
                P(0, 7.9f)
            ),
            new ExplorationTaskSet(
                2,
                0,
                "完整的前鳍",
                "从岸边看完整的前鳍和连着的石阶。",
                P(3.8f, 3.0f),
                "走近原有石阶",
                "沿岸路向前鳍和石阶的方向走。",
                P(3.8f, 1.5f),
                "把滤芯搬向石桥",
                "搬起岸路上的滤芯，向靠桥方向移一段并放稳。",
                P(4.2f, 4.55f),
                P(3.8f, 2.5f)
            ),
            new ExplorationTaskSet(
                2,
                1,
                "新出现的裂隙",
                "从岸路找石鳍新出现的裂隙。",
                P(3.8f, 3.1f),
                "走到低岸坡",
                "沿岸坡走到能观察裂隙的低处。",
                P(3.8f, 1.6f),
                "桥头放稳滤芯",
                "把滤芯放到靠桥一端仍可承重的岸面。",
                P(4.2f, 4.55f),
                P(3.8f, 2.6f)
            ),
            new ExplorationTaskSet(
                2,
                2,
                "废墟的断缘",
                "在岸侧辨认露出的断缘和新散落的碎石。",
                P(3.8f, 3.2f),
                "沿岸走向鳍脚",
                "沿岸路走向近处的鳍脚。",
                P(3.8f, 1.7f),
                "干燥的铺石",
                "搬滤芯越过一小段岸路，在干燥的铺石上放稳。",
                P(4.2f, 4.55f),
                P(3.8f, 2.7f)
            ),
            new ExplorationTaskSet(
                2,
                3,
                "沉降的桥脚",
                "在未沉降的岸路上看较低的桥脚。",
                P(3.8f, 3.3f),
                "接近下沉构件",
                "沿低岸路走近下沉的构件。",
                P(3.8f, 1.85f),
                "搬回平坦岸面",
                "将滤芯从下沉石阶一端搬回平坦岸面。",
                P(3.8f, 2.75f),
                P(4.2f, 4.55f)
            ),
            new ExplorationTaskSet(
                2,
                4,
                "接近水线的桥面",
                "在岸路侧对照较低桥面和水线。",
                P(3.8f, 3.35f),
                "向前鳍走一段",
                "沿岸边铺石向前鳍走一段。",
                P(3.8f, 1.95f),
                "滤芯离开水线",
                "把滤芯移到水线外的可承重岸面并松手放稳。",
                P(4.2f, 4.55f),
                P(3.8f, 2.8f)
            ),
            new ExplorationTaskSet(
                2,
                5,
                "失去桥板的石桥",
                "从岸上确认桥脚、残阶及原来桥板留出的空隙。",
                P(3.8f, 3.5f),
                "沿残存岸路向前",
                "沿残存岸路走到能看见另一侧鳍脚的位置。",
                P(3.8f, 2.05f),
                "低岸铺石上的滤芯",
                "把滤芯搬到前鳍附近平整的低岸铺石上。",
                P(4.2f, 4.55f),
                P(4.6f, 2.13f, -.027f)
            ),
        };

        private static readonly Dictionary<NodeId, ExplorationTaskSet> ByNode = Index();
        public static IReadOnlyList<ExplorationTaskSet> All { get; } = Array.AsReadOnly(Entries);

        public static bool TryGet(NodeId node, out ExplorationTaskSet tasks) =>
            ByNode.TryGetValue(node, out tasks);

        public static string ComparisonCheckpoint(NodeId node) =>
            TowerComparison + "/" + node.Stage;

        internal static IReadOnlyList<ObservationTarget> Targets(int place, int era) =>
            SightTargets[place * DestinationHistory.StageCount + era];

        private static ObservationTarget T(string part, float x, float y, float z) =>
            new ObservationTarget(part, new Vector3(x, y, z));

        private static Dictionary<NodeId, ExplorationTaskSet> Index()
        {
            var index = new Dictionary<NodeId, ExplorationTaskSet>();
            foreach (var entry in Entries)
                index.Add(entry.Node, entry);
            return index;
        }

        // Authored node-local ground coordinates. The active epoch's colliders provide floor height.
        private static Vector3 P(float x, float z, float ground = 0) => new Vector3(x, ground, z);
    }
}
