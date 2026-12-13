using System;
using Hyperway.Input;
using Hyperway.World;
using UnityEngine;
using UnityEngine.UI;

namespace Hyperway.UI
{
    public sealed partial class M0Hud
    {
        private GameObject _handbook;
        private Text _bookmarkText;
        private Text _exitTab;
        private Text _bookmarkTab;
        private Text _previousRevisitPage;
        private Text _nextRevisitPage;
        private readonly Text[] _revisitRows = new Text[5];
        private readonly Text[] _removeRows = new Text[5];
        private ExplorationTasks _tasks;
        private ExplorationProfile _profile;
        private M0Corridor _journey;
        private Action<RevisitPoint> _revisit;
        private int _bookmarkPage;
        private int _revisitSelection;
        private bool _showBookmarks;
        private GameObject _revisitPanel;

        private bool HandbookOpen => _handbook != null && _handbook.activeSelf;
        internal bool RevisitOpen => _revisitPanel != null && _revisitPanel.activeSelf;

        public void ConfigureHandbook(
            M0Corridor route,
            ExplorationTasks tasks,
            ExplorationProfile profile,
            Action<RevisitPoint> revisit
        )
        {
            _journey = route;
            _tasks = tasks;
            _profile = profile;
            _revisit = revisit;
            BuildHandbook();
            BuildRevisitPanel();
            AddButton(_help.transform, new Vector2(222, 16), 107, "任务手册", ShowHandbook);
            AddButton(_help.transform, new Vector2(333, 16), 75, "关于", ShowAbout);
        }

        public void ConfigureRevisitMap(RevisitNavigator navigator) =>
            _navigation.Revisit = navigator;

        public void ToggleFieldGuide()
        {
            if (_handbook == null)
            {
                ToggleHelp();
                return;
            }
            if (HandbookOpen || RevisitOpen)
                CloseTaskPanel();
            else if (_help.activeSelf)
                ToggleHelp();
            else
                ShowHandbook();
        }

        private void ShowHandbook()
        {
            _help.SetActive(false);
            _revisitPanel.SetActive(false);
            _profile.ReachTaskCheckpoint("field-guide-opened");
            _handbook.SetActive(true);
            _handbook.transform.SetAsLastSibling();
            ShowTaskList();
            RefreshHandbook();
            NotifyGuideChanged();
        }

        private void ShowControls()
        {
            _handbook.SetActive(false);
            ToggleHelp();
        }

        private void ShowAbout()
        {
            _help.SetActive(false);
            _handbook.SetActive(true);
            _handbook.transform.SetAsLastSibling();
            _openedTask = -1;
            _taskList.SetActive(false);
            _taskDetails.SetActive(false);
            _about.SetActive(true);
            NotifyGuideChanged();
        }

        private void CloseTaskPanel()
        {
            _handbook.SetActive(false);
            _revisitPanel.SetActive(false);
            NotifyGuideChanged();
        }

        private void BuildRevisitPanel()
        {
            var bookmarkToggle = AddButton(transform, Vector2.zero, 102, "再访  J", ToggleRevisit);
            var toggle = (RectTransform)bookmarkToggle.transform.parent;
            Anchor(toggle, Vector2.zero, Vector2.zero, 222, 23);
            var panel = (RectTransform)
                Panel("Revisit points", transform, 0, 0, 535, 296, Ink).transform;
            _revisitPanel = panel.gameObject;
            Anchor(panel, Vector2.zero, Vector2.zero, 173, 61);
            Label(panel, "Title", 20, 11, 180, 34, 24).text = "再访地点";
            AddButton(panel, new Vector2(245, 13), 142, "标记位置  B", MarkCurrentPlace);
            AddButton(panel, new Vector2(424, 13), 93, "关闭 Esc", CloseTaskPanel);
            _exitTab = AddButton(
                panel,
                new Vector2(16, 51),
                152,
                "最近三次退出",
                () => SelectRevisitList(false)
            );
            _bookmarkTab = AddButton(
                panel,
                new Vector2(174, 51),
                138,
                "永久标记",
                () => SelectRevisitList(true)
            );
            _bookmarkText = Label(panel, "Saved locations status", 24, 88, 474, 25, 15);
            for (int i = 0; i < _revisitRows.Length; i++)
            {
                int row = i;
                _revisitRows[i] = AddButton(
                    panel,
                    new Vector2(14, 111 + 28 * i),
                    420,
                    "",
                    () => Revisit(row)
                );
                _revisitRows[i].alignment = TextAnchor.MiddleLeft;
                _revisitRows[i].fontSize = 15;
                _removeRows[i] = AddButton(
                    panel,
                    new Vector2(434, 111 + 28 * i),
                    76,
                    "删除",
                    () =>
                    {
                        _profile.RemoveBookmark(_bookmarkPage * _revisitRows.Length + row);
                        RefreshRevisit();
                    }
                );
                _removeRows[i].fontSize = 14;
            }
            _previousRevisitPage = AddButton(
                panel,
                new Vector2(326, 51),
                84,
                "上一页",
                () => RevisitPage(-1)
            );
            _nextRevisitPage = AddButton(
                panel,
                new Vector2(426, 51),
                84,
                "下一页",
                () => RevisitPage(1)
            );
            _revisitPanel.SetActive(false);
        }

        public void ToggleRevisit()
        {
            if (_revisitPanel == null)
                return;
            if (RevisitOpen)
            {
                CloseTaskPanel();
                return;
            }
            _help.SetActive(false);
            _handbook.SetActive(false);
            _revisitPanel.SetActive(true);
            _revisitPanel.transform.SetAsLastSibling();
            SelectRevisitList(false);
            NotifyGuideChanged();
        }

        private void SelectRevisitList(bool bookmarks)
        {
            _showBookmarks = bookmarks;
            _bookmarkPage = 0;
            _revisitSelection = 0;
            RefreshRevisit();
        }

        private void RevisitPage(int direction)
        {
            if (!_showBookmarks)
                return;
            _revisitSelection = 0;
            _bookmarkPage = Mathf.Clamp(
                _bookmarkPage + direction,
                0,
                Mathf.Max(0, (_profile.Bookmarks.Count - 1) / _revisitRows.Length)
            );
            RefreshRevisit();
        }

        internal void ReadRevisitMenu(OperationIntent intent, bool changeList, bool mark)
        {
            if (!RevisitOpen)
                return;
            if (intent.Cancel)
            {
                CloseTaskPanel();
                return;
            }
            if (changeList)
                SelectRevisitList(!_showBookmarks);
            if (mark)
                MarkCurrentPlace();

            int count = _showBookmarks ? _profile.Bookmarks.Count : _profile.RecentExits.Count;
            if (count == 0)
                return;
            if (intent.StageStep != 0)
            {
                int total =
                    _bookmarkPage * _revisitRows.Length + _revisitSelection + intent.StageStep;
                total = (total + count) % count;
                _bookmarkPage = total / _revisitRows.Length;
                _revisitSelection = total % _revisitRows.Length;
                RefreshRevisit();
            }
            if (intent.Confirm)
                Revisit(_revisitSelection);
        }

        private void MarkCurrentPlace()
        {
            var world = _journey.World;
            var node = world.Node(world.Session.CurrentNode);
            bool saved = _profile.AddBookmark(
                new RevisitPoint(
                    node.Id,
                    node.Frame.InverseTransformPoint(world.Explorer.position),
                    DateTimeOffset.UtcNow
                )
            );
            SelectRevisitList(true);
            if (!saved)
                _bookmarkText.text = "标记已满，请先删除一处。";
            _profile.Flush();
        }

        private void RefreshRevisit()
        {
            var points = _showBookmarks ? _profile.Bookmarks : _profile.RecentExits;
            if (_bookmarkPage > 0 && _bookmarkPage * _revisitRows.Length >= points.Count)
                _bookmarkPage--;
            int rows = points.Count - _bookmarkPage * _revisitRows.Length;
            _exitTab.color = _showBookmarks ? Muted : Accent;
            _bookmarkTab.color = _showBookmarks ? Accent : Muted;
            _previousRevisitPage.transform.parent.gameObject.SetActive(
                _showBookmarks && _bookmarkPage > 0
            );
            _nextRevisitPage.transform.parent.gameObject.SetActive(
                _showBookmarks && rows > _revisitRows.Length
            );
            _revisitSelection = Mathf.Clamp(
                _revisitSelection,
                0,
                Mathf.Clamp(rows - 1, 0, _revisitRows.Length - 1)
            );
            _bookmarkText.text =
                points.Count == 0
                    ? (_showBookmarks ? "用「标记位置」添加地点。" : "退出后会在这里留下位置。")
                    : "↑↓ 选位置　Enter 再访　Tab 切换列表";
            for (int row = 0; row < _revisitRows.Length; row++)
            {
                int index = _bookmarkPage * _revisitRows.Length + row;
                bool visible = index < points.Count;
                _revisitRows[row].transform.parent.gameObject.SetActive(visible);
                _removeRows[row].transform.parent.gameObject.SetActive(visible && _showBookmarks);
                if (!visible)
                    continue;
                var point = points[index];
                bool known = _journey.World.TryGetNode(point.Node, out var space);
                string label = known ? space.Label : "旧标记 · 无法定位";
                _revisitRows[row].color = row == _revisitSelection ? Accent : Pale;
                _revisitRows[row].text = $"{point.RecordedAt.ToLocalTime():MM-dd HH:mm}  {label}";
            }
        }

        private void Revisit(int row)
        {
            var points = _showBookmarks ? _profile.Bookmarks : _profile.RecentExits;
            int index = _bookmarkPage * _revisitRows.Length + row;
            if (index >= points.Count)
                return;
            CloseTaskPanel();
            _revisit(points[index]);
        }

        private Light _hintLight;
        private AudioSource _hintAudio;
        private float _hintUntil;
        private NodeId _hintNode;

        private void ShowTaskHint(Vector3 target)
        {
            if (_hintLight == null)
            {
                var cue = new GameObject("Requested exploration hint");
                cue.transform.SetParent(_journey.transform, false);
                _hintLight = cue.AddComponent<Light>();
                _hintLight.type = LightType.Point;
                _hintLight.color = Accent;
                _hintLight.range = 2.8f;
                _hintAudio = cue.AddComponent<AudioSource>();
                _hintAudio.playOnAwake = false;
                _hintAudio.spatialBlend = .7f;
                _hintAudio.maxDistance = 20;
                const int frequency = 22050;
                var tone = new float[frequency / 4];
                for (int i = 0; i < tone.Length; i++)
                {
                    float time = (float)i / frequency;
                    tone[i] =
                        Mathf.Sin(time * 2 * Mathf.PI * 610)
                        * Mathf.Sin(Mathf.PI * i / tone.Length)
                        * .20f;
                }
                var clip = AudioClip.Create("Clue", tone.Length, 1, frequency, false);
                clip.SetData(tone, 0);
                _hintAudio.clip = clip;
            }
            _hintLight.transform.position = target + Vector3.up * .45f;
            _hintLight.enabled = true;
            _hintNode = _tasks.Current;
            _hintUntil = Time.unscaledTime + 4f;
            if (_profile.MusicLevel != 0)
                _hintAudio.Play();
        }

        public string TaskHint()
        {
            if (_hintLight == null || !_hintLight.enabled)
                return null;
            if (Time.unscaledTime >= _hintUntil || !_tasks.Current.Equals(_hintNode))
            {
                _hintLight.enabled = false;
                return null;
            }
            _hintLight.intensity = 3f + Mathf.Sin(Time.unscaledTime * 6f) * 2f;
            var view = _journey.View.transform;
            var offset = view.InverseTransformPoint(_hintLight.transform.position);
            return $"线索　{ExplorationNavigation.Bearing(offset)}　{offset.magnitude:F1} 米";
        }
    }
}
