using System;
using System.Collections.Generic;
using Hyperway.World;
using UnityEngine;
using UnityEngine.UI;

namespace Hyperway.UI
{
    public sealed partial class M0Hud
    {
        private const float HandbookWidth = 690;
        private const float HandbookHeight = 522;
        private const float TaskViewportHeight = 272;
        private const float TaskRowHeight = 38;
        private const int TasksPerEra = 3;
        private readonly List<TaskRow> _taskRows = new List<TaskRow>();
        private readonly List<(ExplorationTaskSet Era, Text State)> _eraStates =
            new List<(ExplorationTaskSet, Text)>();
        private readonly float[] _placePositions = new float[HistoryJunction.Places.Length];
        private GameObject _taskList;
        private GameObject _taskDetails;
        private GameObject _about;
        private RectTransform _taskContent;
        private ScrollRect _taskScroll;
        private RawImage _rankBadge;
        private Text _rankName;
        private Text _rankExperience;
        private Text _rankNext;
        private Text _taskCompletion;
        private RectTransform _rankProgressFill;
        private static readonly string[] RankBadges =
        {
            "FirstVisit",
            "CorridorTrail",
            "EraObserver",
            "SpacetimeSurveyor",
            "SpacetimeNavigator",
        };
        private int _focusedTask = -1;
        private int _openedTask = -1;
        private int _shownExperience = -1;
        private Text _detailEra;
        private Text _detailTitle;
        private Text _detailStatus;
        private Text _detailDescription;
        private Text _restoreTaskObject;

        internal bool HandbookVisible => HandbookOpen;
        internal string HandbookMode =>
            !HandbookOpen ? ""
            : _about.activeSelf ? "about"
            : _openedTask < 0 ? "list"
            : "detail";
        internal string OpenTaskId => _openedTask < 0 ? null : _taskRows[_openedTask].Id;
        internal float HandbookScroll =>
            _taskScroll == null ? 1 : _taskScroll.verticalNormalizedPosition;

        private sealed class TaskRow
        {
            public ExplorationTaskSet Era;
            public int Kind;
            public float Top;
            public Text Title;
            public Text Status;

            public string Name =>
                Kind == 0 ? Era.ObservationTitle
                : Kind == 1 ? Era.JourneyTitle
                : Era.ExperimentTitle;
            public string Category =>
                Kind == 0 ? "观察"
                : Kind == 1 ? "移动"
                : "物体操作";
            public string Description =>
                Kind == 0 ? Era.Observation
                : Kind == 1 ? Era.Journey
                : Era.Experiment;
            public string Id =>
                Kind == 0 ? Era.ObservationId
                : Kind == 1 ? Era.JourneyId
                : Era.ExperimentId;
            public int Experience =>
                Kind == 0
                    ? (
                        Era.IsTowerComparison
                            ? ExplorationTaskCatalog.ComparisonExperience
                            : ExplorationTaskCatalog.ObserveExperience
                    )
                : Kind == 1 ? ExplorationTaskCatalog.WalkExperience
                : ExplorationTaskCatalog.ObjectExperience;
        }

        private void BuildHandbook()
        {
            RectTransform book = Group(
                transform,
                "Exploration handbook",
                0,
                0,
                HandbookWidth,
                HandbookHeight
            );
            _handbook = book.gameObject;
            Anchor(book, new Vector2(0, .5f), new Vector2(0, .5f), 22, 0);

            var paper = new GameObject(
                "Bound journal cover",
                typeof(RectTransform),
                typeof(HandbookPaper)
            );
            Rect(paper, book, Vector2.zero, new Vector2(HandbookWidth, HandbookHeight));
            paper.GetComponent<HandbookPaper>().raycastTarget = false;

            AddButton(book, new Vector2(316, 24), 78, "任务", ShowTaskList);
            AddButton(book, new Vector2(400, 24), 98, "操作指南", ShowControls);
            AddButton(book, new Vector2(498, 24), 68, "关于", ShowAbout);
            AddButton(book, new Vector2(563, 24), 88, "关闭  F1", ToggleFieldGuide);
            var list = Group(book, "All tasks", 0, 0, HandbookWidth, HandbookHeight);
            _taskList = list.gameObject;
            var title = Label(list, "Title", 45, 29, 255, 30, 27);
            title.fontStyle = FontStyle.Bold;
            title.text = "探索手册";
            BuildRankProgress(list);
            for (int place = 0; place < HistoryJunction.Places.Length; place++)
            {
                int section = place;
                var jump = AddButton(
                    list,
                    new Vector2(44 + place * 123, 162),
                    112,
                    HistoryJunction.Labels[place],
                    () => JumpToPlace(section)
                );
                jump.alignment = TextAnchor.MiddleLeft;
                jump.fontSize = 15;
                jump.color = Accent;
            }
            _taskCompletion = Label(list, "Completed tasks", 468, 162, 172, 32, 14);
            _taskCompletion.alignment = TextAnchor.MiddleRight;
            _taskCompletion.color = Muted;
            FieldGraphic.Create(
                list,
                "Task navigation divider",
                FieldGraphic.Shape.Rule,
                44,
                199,
                596,
                .75f,
                new Color(.70f, .55f, .34f, .36f)
            );

            BuildScrollableTasks(list);
            BuildTaskDetails(book);
            var about = Group(book, "About", 0, 0, HandbookWidth, HandbookHeight);
            _about = about.gameObject;
            var app = Label(about, "Application name", 45, 115, 565, 48, 34);
            app.fontStyle = FontStyle.Bold;
            app.text = Application.productName;
            Label(about, "Application version", 45, 171, 565, 36, 20).text =
                $"版本 {Application.version}";
            _about.SetActive(false);
            _handbook.SetActive(false);
        }

        private void BuildRankProgress(Transform list)
        {
            var progress = Group(list, "Exploration progress", 44, 74, 596, 72);
            var badge = new GameObject("Rank badge", typeof(RectTransform), typeof(RawImage));
            Rect(badge, progress, new Vector2(12, 8), new Vector2(56, 56));
            _rankBadge = badge.GetComponent<RawImage>();
            _rankBadge.raycastTarget = false;
            _rankName = Label(progress, "Current rank", 82, 9, 263, 27, 21);
            _rankName.fontStyle = FontStyle.Bold;
            _rankName.color = Accent;
            _rankExperience = Label(progress, "Total experience", 364, 9, 216, 27, 19);
            _rankExperience.alignment = TextAnchor.MiddleRight;
            var track = Panel(
                "Rank progress track",
                progress,
                82,
                50,
                271,
                4,
                new Color(.43f, .31f, .18f)
            ).transform;
            _rankProgressFill = (RectTransform)
                Panel("Rank progress fill", track, 0, 0, 0, 4, Accent).transform;
            _rankProgressFill.anchorMin = Vector2.zero;
            _rankProgressFill.anchorMax = Vector2.up;
            _rankProgressFill.offsetMin = _rankProgressFill.offsetMax = Vector2.zero;
            _rankNext = Label(progress, "Next rank", 364, 40, 216, 24, 14);
            _rankNext.alignment = TextAnchor.MiddleRight;
            _rankNext.color = Muted;
        }

        private void BuildScrollableTasks(Transform list)
        {
            var frame = new GameObject("Task scroll", typeof(RectTransform), typeof(ScrollRect));
            Rect(frame, list, new Vector2(45, 208), new Vector2(595, TaskViewportHeight));
            _taskScroll = frame.GetComponent<ScrollRect>();
            var viewport = new GameObject(
                "Task viewport",
                typeof(RectTransform),
                typeof(RectMask2D),
                typeof(Image)
            );
            RectTransform mask = Rect(
                viewport,
                frame.transform,
                Vector2.zero,
                new Vector2(578, TaskViewportHeight)
            );
            viewport.GetComponent<Image>().color = Color.clear;
            viewport.GetComponent<RectMask2D>().softness = new Vector2Int(0, 6);
            _taskContent = Group(viewport.transform, "54 task entries", 0, 0, 578, 0);
            _taskScroll.viewport = mask;
            _taskScroll.content = _taskContent;
            _taskScroll.horizontal = false;
            _taskScroll.vertical = true;
            _taskScroll.movementType = ScrollRect.MovementType.Clamped;
            _taskScroll.scrollSensitivity = 34;

            float y = 4;
            for (int p = 0; p < HistoryJunction.Labels.Length; p++)
            {
                _placePositions[p] = y;
                var heading = Label(_taskContent, "Place", 0, Mathf.RoundToInt(y), 300, 34, 20);
                heading.text = HistoryJunction.Labels[p];
                heading.color = Accent;
                heading.fontStyle = FontStyle.Bold;
                y += 41;
                for (int era = 0; era < DestinationHistory.StageCount; era++)
                {
                    var entry = ExplorationTaskCatalog.All[p * DestinationHistory.StageCount + era];
                    int top = Mathf.RoundToInt(y);
                    var eraHeader = Group(_taskContent, "Era heading", 0, top, 578, 29);
                    var age = Label(eraHeader, "Era", 0, 0, 465, 29, 15);
                    age.text = entry.EraLabel;
                    age.color = Muted;
                    age.fontStyle = FontStyle.Bold;
                    var seen = Label(eraHeader, "Discovery", 476, 0, 94, 29, 13);
                    seen.alignment = TextAnchor.MiddleRight;
                    _eraStates.Add((entry, seen));
                    y += 33;
                    for (int kind = 0; kind < TasksPerEra; kind++)
                    {
                        AddTaskRow(entry, kind, y);
                        y += TaskRowHeight;
                    }
                    y += 15;
                }
                y += 12;
            }
            _taskContent.sizeDelta = new Vector2(578, y);
            BuildTaskScrollbar(frame.transform);
        }

        private void AddTaskRow(ExplorationTaskSet entry, int kind, float y)
        {
            int index = _taskRows.Count;
            var row = new TaskRow
            {
                Era = entry,
                Kind = kind,
                Top = y,
            };
            row.Title = AddButton(
                _taskContent,
                new Vector2(0, y),
                578,
                row.Name,
                () => ShowTask(index)
            );
            row.Title.fontSize = 17;
            row.Title.alignment = TextAnchor.MiddleLeft;
            row.Title.rectTransform.anchoredPosition = new Vector2(82, 0);
            row.Title.rectTransform.sizeDelta = new Vector2(364, 32);
            Transform line = row.Title.transform.parent;
            var category = Label(line, "Task type", 9, 0, 73, 32, 14);
            category.text = row.Category;
            category.color = Muted;
            row.Status = Label(line, "Task progress", 445, 0, 111, 32, 14);
            row.Status.alignment = TextAnchor.MiddleRight;
            var arrow = Label(line, "Open task", 561, 0, 16, 32, 17);
            arrow.text = "›";
            arrow.color = Accent;
            _taskRows.Add(row);
        }

        private void BuildTaskScrollbar(Transform parent)
        {
            var track = new GameObject(
                "Task scroll track",
                typeof(RectTransform),
                typeof(Image),
                typeof(Scrollbar)
            );
            Rect(track, parent, new Vector2(587, 4), new Vector2(3, TaskViewportHeight - 8));
            track.GetComponent<Image>().color = new Color(.89f, .73f, .49f, .15f);
            var handle = new GameObject("Task scroll thumb", typeof(RectTransform), typeof(Image));
            RectTransform thumb = Rect(handle, track.transform, Vector2.zero, new Vector2(3, 30));
            handle.GetComponent<Image>().color = new Color(.89f, .73f, .49f, .60f);
            var scroll = track.GetComponent<Scrollbar>();
            scroll.handleRect = thumb;
            scroll.direction = Scrollbar.Direction.BottomToTop;
            scroll.targetGraphic = handle.GetComponent<Image>();
            _taskScroll.verticalScrollbar = scroll;
        }

        private void BuildTaskDetails(Transform book)
        {
            var page = Group(book, "Task details", 0, 0, HandbookWidth, HandbookHeight);
            _taskDetails = page.gameObject;
            var back = AddButton(page, new Vector2(44, 28), 142, "‹  全部任务", ShowTaskList);
            back.alignment = TextAnchor.MiddleLeft;
            back.color = Accent;
            _detailEra = Label(page, "Place and era", 45, 99, 595, 27, 16);
            _detailEra.color = Muted;
            _detailTitle = Label(page, "Task title", 43, 130, 592, 49, 31);
            _detailTitle.fontStyle = FontStyle.Bold;
            _detailStatus = Label(page, "Task result", 45, 184, 590, 29, 15);
            _detailStatus.color = Accent;
            FieldGraphic.Create(
                page,
                "Objective divider",
                FieldGraphic.Shape.Rule,
                44,
                229,
                589,
                1,
                Accent
            );
            _detailDescription = Label(page, "Task objective", 46, 256, 540, 106, 19);
            _detailDescription.alignment = TextAnchor.UpperLeft;
            _detailDescription.lineSpacing = 1.23f;
            var hint = AddButton(page, new Vector2(44, 382), 108, "找线索  ›", ShowTaskClue);
            hint.color = Accent;
            hint.alignment = TextAnchor.MiddleLeft;
            _restoreTaskObject = AddButton(
                page,
                new Vector2(177, 382),
                178,
                "复位此年代滤芯",
                RestoreTaskObject
            );
            _restoreTaskObject.alignment = TextAnchor.MiddleLeft;
            _taskDetails.SetActive(false);
        }

        private void RefreshHandbook()
        {
            _shownExperience = _profile.Experience;
            int distinct = _taskRows.Count - 1; // The comparison is listed under two eras.
            var rank = _profile.RankProgress;
            _rankBadge.texture = Resources.Load<Texture2D>(
                $"HandbookRanks/{RankBadges[rank.Index]}"
            );
            _rankName.text = rank.Name;
            _rankExperience.text = $"{_shownExperience} 经验";
            _taskCompletion.text = $"任务 {_profile.CompletedTaskCount}/{distinct}";
            _rankNext.text = rank.NextMinimum is int next
                ? $"距{rank.NextName} {next - _shownExperience}"
                : "已达最高段位";
            float fraction = rank.NextMinimum is int threshold
                ? Mathf.InverseLerp(rank.Minimum, threshold, _shownExperience)
                : 1f;
            _rankProgressFill.anchorMax = new Vector2(fraction, 1f);
            foreach (var row in _taskRows)
            {
                bool done = _profile.CompletedTask(row.Id);
                row.Status.text = done ? "已完成" : $"+{row.Experience}";
                row.Status.color = done ? Accent : Muted;
            }
            foreach (var era in _eraStates)
            {
                era.State.text = _profile.Visited(era.Era.Node) ? "已到访" : "";
                era.State.color = Accent;
            }
            if (_openedTask >= 0)
                SetTaskDetails(_taskRows[_openedTask]);
        }

        private void SetTaskDetails(TaskRow row)
        {
            _detailEra.text = row.Era.PlaceLabel + " · " + row.Era.EraLabel;
            _detailTitle.text = row.Name;
            _detailStatus.text =
                row.Category
                + " · "
                + (_profile.CompletedTask(row.Id) ? "已完成" : $"+{row.Experience} 经验");
            _detailDescription.text = row.Description;
            _restoreTaskObject.transform.parent.gameObject.SetActive(row.Kind == 2);
        }

        private void ShowTask(int index)
        {
            FocusTask(index);
            _openedTask = index;
            _taskScroll.StopMovement();
            _taskList.SetActive(false);
            _taskDetails.SetActive(true);
            SetTaskDetails(_taskRows[index]);
        }

        private void ShowTaskList()
        {
            _openedTask = -1;
            _about.SetActive(false);
            _taskDetails.SetActive(false);
            _taskList.SetActive(true);
        }

        internal void CloseOrBack()
        {
            if (HandbookOpen && (_openedTask >= 0 || _about.activeSelf))
                ShowTaskList();
            else
                ToggleFieldGuide();
        }

        internal void ReadHandbookKeys(int movement, bool open)
        {
            if (!HandbookOpen || _openedTask >= 0 || _about.activeSelf)
                return;
            if (movement != 0)
            {
                FocusTask(
                    _focusedTask < 0
                        ? 0
                        : Mathf.Clamp(_focusedTask + movement, 0, _taskRows.Count - 1)
                );
                float top = (1 - _taskScroll.verticalNormalizedPosition) * MaxTaskScroll;
                float row = _taskRows[_focusedTask].Top;
                if (row < top + 6)
                    ScrollTo(row - 40);
                else if (row + TaskRowHeight > top + TaskViewportHeight - 6)
                    ScrollTo(row - TaskViewportHeight + TaskRowHeight + 8);
            }
            if (open)
                ShowTask(Mathf.Max(0, _focusedTask));
        }

        private void FocusTask(int index)
        {
            if (_focusedTask >= 0)
                _taskRows[_focusedTask].Title.color = Pale;
            _focusedTask = index;
            _taskRows[index].Title.color = Accent;
        }

        private float MaxTaskScroll => Mathf.Max(1, _taskContent.rect.height - TaskViewportHeight);

        private void ScrollTo(float y)
        {
            _taskScroll.StopMovement();
            _taskScroll.verticalNormalizedPosition = 1 - Mathf.Clamp01(y / MaxTaskScroll);
        }

        private void JumpToPlace(int section)
        {
            FocusTask(section * DestinationHistory.StageCount * TasksPerEra);
            ScrollTo(_placePositions[section] - 4);
        }

        private void ShowTaskClue()
        {
            TaskRow row = _taskRows[_openedTask];
            Vector3? target = _tasks.Hint(row.Era, row.Kind);
            CloseTaskPanel();
            if (!target.HasValue)
            {
                _tasks.Show("前往手册所选年代，再查看当地线索。");
                return;
            }
            ShowTaskHint(target.Value);
        }

        private void RestoreTaskObject()
        {
            _tasks.RestoreObject(_taskRows[_openedTask].Era);
            CloseTaskPanel();
        }

        private void LayoutHandbook(float margin, float width, float height)
        {
            if (!HandbookOpen)
                return;
            var book = (RectTransform)_handbook.transform;
            book.localScale =
                Vector3.one
                * Mathf.Clamp(
                    Mathf.Min(width / HandbookWidth, (height - 40) / HandbookHeight),
                    .4f,
                    1
                );
            book.anchoredPosition = new Vector2(margin, 0);
            if (_shownExperience != _profile.Experience)
                RefreshHandbook();
        }
    }
}
