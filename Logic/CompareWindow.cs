using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using BlackStartX.GestureManager;

namespace AvatarNetworkPreview
{
    public class CompareWindow : EditorWindow
    {
        private enum ViewMode
        {
            Local,
            Remote,
            Both
        }

        private const double REPAINT_INTERVAL = 1.0 / 30.0;
        private const double MANAGER_SCAN_INTERVAL = 0.5;
        private const string DISCORD_URL = "https://discord.gg/rcCCkbDsY3";
        private const string GITHUB_URL = "https://github.com/Nymmh/vrc-unity-network-preview";
        private static readonly string APP_VERSION = GetAppVersion();
        private static readonly GUIContent FIT_BUTTON = new GUIContent("Fit", "Reset zoom and pan");
        private static readonly string[] VIEW_TABS = { "Local", "Network", "Both" };
        private static GUIStyle footerLeftStyle;

        [SerializeField] private ViewMode view = ViewMode.Both;
        [SerializeField] private string selectedRole = "FX";
        [SerializeField] private int selectedLayerIdx;
        [SerializeField] private int selectedMachineIdx;
        [SerializeField] private float graphZoom = 1f;
        [SerializeField] private Vector2 graphPan;
        [SerializeField] private GameObject remote;
        [SerializeField] private bool showParameters;

        private GraphPain localPane = new GraphPain();
        private GraphPain remotePane = new GraphPain();
        private Vector2 paramScroll;
        private string statusMessage;
        private double nextRepaintAt;
        private double nextManagerScanAt;
        private bool userClearedSource;
        private GestureManager[] cachedManagers;

        private static string GetAppVersion()
        {
            var v = typeof(CompareWindow).Assembly.GetName().Version;
            if (v != null && (v.Major > 0 || v.Minor > 0 || v.Build > 0))
            {
                return $"v{v.Major}.{v.Minor}.{v.Build}";
            }
            return "error";
        }

        private void OnEnable()
        {
            EditorApplication.update += CheckRepaint;
            RefreshManagers();
        }

        private void OnDisable()
        {
            EditorApplication.update -= CheckRepaint;
        }

        private void OnHierarchyChange()
        {
            RefreshManagers();
        }

        private void RefreshManagers()
        {
            cachedManagers = FindObjectsOfType<GestureManager>();
            nextManagerScanAt = EditorApplication.timeSinceStartup + MANAGER_SCAN_INTERVAL;
        }

        private void CheckRepaint()
        {
            if (!EditorApplication.isPlaying) return;

            double now = EditorApplication.timeSinceStartup;
            if (now >= nextManagerScanAt) RefreshManagers();
            if (now < nextRepaintAt) return;

            nextRepaintAt = now + REPAINT_INTERVAL;
            Repaint();
        }

        private void ResetView()
        {
            graphZoom = 1f;
            graphPan = Vector2.zero;
        }

        private void OnGUI()
        {
            if (!EditorApplication.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play Mode and activate an avatar with Gesture Manager", MessageType.Info);
                GUILayout.FlexibleSpace();
                DrawFooter();
                return;
            }

            DrawSourceSelector();

            var localAvi = Preview.GetLocalAvatar();
            DrawCloneControls(localAvi);
            DrawRoleSelector(localAvi);

            var localLive = localAvi ? Preview.GetLayer(localAvi, selectedRole) : null;
            var remoteLive = remote ? Preview.GetLayer(remote, selectedRole) : null;

            if (localLive.HasValue)
            {
                DrawGraphSelectors(localPane, localLive.Value);
            }
            else if (remoteLive.HasValue)
            {
                DrawGraphSelectors(remotePane, remoteLive.Value);
            }

            view = (ViewMode)GUILayout.Toolbar((int)view, VIEW_TABS);

            if (!string.IsNullOrEmpty(statusMessage))
            {
                EditorGUILayout.HelpBox(statusMessage, MessageType.Warning);
            }

            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            bool isSplit = view == ViewMode.Both;
            float paneWidth = (position.width - (isSplit ? 16f : 8f)) / (isSplit ? 2f : 1f);

            if (view != ViewMode.Remote)
            {
                DrawPane("Local", localPane, localAvi, localLive, "Select an avatar above", paneWidth);
            }
            if (view != ViewMode.Local)
            {
                DrawPane("Network", remotePane, remote, remoteLive, "Spawn a clone avatar to view the controller", paneWidth);
            }
            GUILayout.EndHorizontal();

            showParameters = EditorGUILayout.Foldout(showParameters, "Expression parameters", true);
            if (showParameters && localAvi)
            {
                DrawParamTable(localAvi);
            }

            DrawFooter();
        }

        private void DrawFooter()
        {
            if (footerLeftStyle == null)
            {
                footerLeftStyle = new GUIStyle(EditorStyles.centeredGreyMiniLabel);
                footerLeftStyle.alignment = TextAnchor.MiddleLeft;
            }

            var footerRect = EditorGUILayout.GetControlRect(false, 20f);
            EditorGUI.DrawRect(new Rect(footerRect.x, footerRect.y, footerRect.width, 1f), new Color(0f, 0f, 0f, 0.25f));
            footerRect.y += 3f;
            footerRect.height -= 3f;

            GUI.Label(footerRect, APP_VERSION, footerLeftStyle);
            GUI.Label(footerRect, "Nymh", EditorStyles.centeredGreyMiniLabel);

            var githubRect = new Rect(footerRect.xMax - 64f, footerRect.y, 64f, footerRect.height);
            var discordRect = new Rect(githubRect.x - 68f, footerRect.y, 64f, footerRect.height);

            if (GUI.Button(discordRect, "Discord", EditorStyles.miniButton))
            {
                EditorGUIUtility.systemCopyBuffer = DISCORD_URL;
                ShowNotification(new GUIContent("Copied Discord link"), 1.5);
            }

            if (GUI.Button(githubRect, "GitHub", EditorStyles.miniButton))
            {
                EditorGUIUtility.systemCopyBuffer = GITHUB_URL;
                ShowNotification(new GUIContent("Copied GitHub link"), 1.5);
            }
        }

        private void DrawGraphSelectors(GraphPain srcPane, LiveLayer live)
        {
            if (!srcPane.SyncLayout(live, selectedLayerIdx, out bool changed)) return;
            if (changed)
            {
                selectedMachineIdx = 0;
                ResetView();
            }

            var layers = srcPane.GetLayerNames();
            if (layers != null && layers.Length > 0)
            {
                selectedLayerIdx = Mathf.Clamp(selectedLayerIdx, 0, layers.Length - 1);
                int picked = EditorGUILayout.Popup("Animator layer", selectedLayerIdx, layers);
                if (picked != selectedLayerIdx)
                {
                    selectedLayerIdx = picked;
                    selectedMachineIdx = 0;
                    srcPane.SyncLayout(live, selectedLayerIdx, out _);
                    ResetView();
                }
            }

            var paths = srcPane.GetMachinePaths();
            if (paths != null && paths.Length > 0)
            {
                selectedMachineIdx = Mathf.Clamp(selectedMachineIdx, 0, paths.Length - 1);
                int parentIdx = srcPane.GetParentMachine(selectedMachineIdx);

                GUILayout.BeginHorizontal();
                int picked = EditorGUILayout.Popup("State machine", selectedMachineIdx, paths);
                if (picked != selectedMachineIdx)
                {
                    selectedMachineIdx = picked;
                    ResetView();
                }

                EditorGUI.BeginDisabledGroup(parentIdx < 0);
                if (GUILayout.Button("Up", EditorStyles.miniButton, GUILayout.Width(32f)))
                {
                    selectedMachineIdx = parentIdx;
                    ResetView();
                }
                EditorGUI.EndDisabledGroup();

                if (GUILayout.Button(FIT_BUTTON, EditorStyles.miniButton, GUILayout.Width(35f)))
                {
                    ResetView();
                }
                GUILayout.EndHorizontal();
            }
        }

        private void DrawSourceSelector()
        {
            if (cachedManagers == null) RefreshManagers();

            var activeManagers = new List<GestureManager>();
            for (int i = 0; i < cachedManagers.Length; i++)
            {
                var manager = cachedManagers[i];
                if (Preview.CheckIfValidSource(manager))
                {
                    activeManagers.Add(manager);
                }
            }

            if (activeManagers.Count != 1) userClearedSource = false;

            var source = Preview.GetSource();
            if ((!source || !Preview.CheckIfValidSource(source)) && activeManagers.Count == 1 && !userClearedSource)
            {
                source = activeManagers[0];
                Preview.SetSource(source);
            }

            int currentIdx = activeManagers.IndexOf(source) + 1;
            var labels = new string[activeManagers.Count + 1];
            labels[0] = "Select Gesture Manager avatar";
            for (int i = 0; i < activeManagers.Count; i++)
            {
                labels[i + 1] = $"{activeManagers[i].Module.Avatar.name} ({activeManagers[i].name})";
            }

            int selectedIdx = EditorGUILayout.Popup("Source avatar", currentIdx, labels);
            if (selectedIdx != currentIdx)
            {
                userClearedSource = selectedIdx == 0;
                Preview.SetSource(selectedIdx > 0 ? activeManagers[selectedIdx - 1] : null);
                remote = null;
                selectedLayerIdx = 0;
                selectedMachineIdx = 0;
                ResetView();
                statusMessage = null;
                Repaint();
                GUIUtility.ExitGUI();
            }
        }

        private void DrawCloneControls(GameObject localAvi)
        {
            GUILayout.BeginHorizontal();

            var activeClones = new List<GameObject>();
            var sessionClones = Preview.GetClones();
            for (int i = 0; i < sessionClones.Count; i++)
            {
                if (sessionClones[i]) activeClones.Add(sessionClones[i]);
            }

            if (!remote || !activeClones.Contains(remote))
            {
                remote = activeClones.Count > 0 ? activeClones[0] : null;
            }

            if (activeClones.Count == 0)
            {
                EditorGUILayout.LabelField("Network clone", "None");
            }
            else
            {
                int currentIdx = activeClones.IndexOf(remote);
                var cloneNames = activeClones.Select(c => c.name).ToArray();
                int pickedIdx = EditorGUILayout.Popup("Network clone", currentIdx, cloneNames);
                remote = activeClones[pickedIdx];
            }

            EditorGUI.BeginDisabledGroup(!localAvi);
            if (GUILayout.Button("Spawn Clone", GUILayout.Width(90f)))
            {
                try
                {
                    remote = Preview.SpawnClone();
                    statusMessage = null;
                }
                catch (Exception e)
                {
                    statusMessage = e.Message;
                }

                if (statusMessage == null)
                {
                    Repaint();
                    GUIUtility.ExitGUI();
                }
            }
            EditorGUI.EndDisabledGroup();

            EditorGUI.BeginDisabledGroup(!remote);
            if (GUILayout.Button("Remove", GUILayout.Width(64f)))
            {
                Preview.RemoveClone(remote);
                remote = null;
                Repaint();
                GUIUtility.ExitGUI();
            }
            EditorGUI.EndDisabledGroup();
            GUILayout.EndHorizontal();

            int delay = EditorGUILayout.IntField("Network delay (ms)", Preview.GetDelayMs());
            if (delay != Preview.GetDelayMs())
            {
                Preview.SetDelayMs(delay);
            }
        }

        private void DrawRoleSelector(GameObject localAvi)
        {
            var availableRoles = new List<string>();
            if (localAvi)
            {
                foreach (var role in Preview.GetRoles(localAvi))
                {
                    if (!string.IsNullOrEmpty(role) && !availableRoles.Contains(role))
                        availableRoles.Add(role);
                }
            }

            if (remote)
            {
                foreach (var role in Preview.GetRoles(remote))
                {
                    if (!string.IsNullOrEmpty(role) && !availableRoles.Contains(role))
                        availableRoles.Add(role);
                }
            }

            if (availableRoles.Count == 0) return;

            if (!string.IsNullOrEmpty(selectedRole) && !availableRoles.Contains(selectedRole))
            {
                availableRoles.Add(selectedRole);
            }

            availableRoles.Sort();
            var roleNames = availableRoles.ToArray();
            int currentIdx = Mathf.Max(0, availableRoles.IndexOf(selectedRole));
            int pickedIdx = EditorGUILayout.Popup("Playable layer", currentIdx, roleNames);

            if (roleNames[pickedIdx] != selectedRole)
            {
                selectedRole = roleNames[pickedIdx];
                selectedLayerIdx = 0;
                selectedMachineIdx = 0;
                ResetView();
            }
        }

        private void DrawPane(string title, GraphPain pane, GameObject target, LiveLayer? liveOpt, string emptyMessage, float paneWidth)
        {
            GUILayout.BeginVertical(EditorStyles.helpBox, GUILayout.Width(paneWidth), GUILayout.ExpandHeight(true));
            GUILayout.Label(target ? $"{title} - {target.name}" : title, EditorStyles.boldLabel);

            if (!target || !liveOpt.HasValue)
            {
                string msg = target ? $"No active {selectedRole} layer on this avatar" : emptyMessage;
                EditorGUILayout.HelpBox(msg, MessageType.Info);
                GUILayout.EndVertical();
                return;
            }

            var live = liveOpt.Value;
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{live.Controller.name}  (weight {live.Weight:0.##})", EditorStyles.miniLabel);

            if (GUILayout.Button("Open in Animator", EditorStyles.miniButton, GUILayout.ExpandWidth(false)))
            {
                int layerCount = live.Playable.GetLayerCount();
                int openIdx = layerCount > 0 ? Mathf.Clamp(selectedLayerIdx, 0, layerCount - 1) : 0;
                statusMessage = AnimatorWindow.OpenForLayer(target, selectedRole, openIdx);
            }
            GUILayout.EndHorizontal();

            if (pane.Draw(live, selectedLayerIdx, ref selectedMachineIdx, ref graphZoom, ref graphPan))
            {
                Repaint();
            }

            GUILayout.EndVertical();
        }

        private void DrawParamTable(GameObject localAvi)
        {
            float scrollHeight = Mathf.Clamp(position.height * 0.26f, 65f, 180f);
            paramScroll = GUILayout.BeginScrollView(paramScroll, GUILayout.Height(scrollHeight));

            GUILayout.BeginHorizontal();
            GUILayout.Label("Parameter", EditorStyles.boldLabel);
            GUILayout.Label("Sync", GUILayout.Width(88f));
            GUILayout.Label("Local", GUILayout.Width(64f));
            GUILayout.Label("Network", GUILayout.Width(64f));
            GUILayout.EndHorizontal();

            var paramList = Preview.GetParameters();
            for (int i = 0; i < paramList.Count; i++)
            {
                var entry = paramList[i];
                GUILayout.BeginHorizontal();
                GUILayout.Label(entry.Name);
                GUILayout.Label(entry.IsSynced ? "Synced" : "Local only", GUILayout.Width(88f));

                float localVal = Preview.GetParamValue(localAvi, entry.Name);
                GUILayout.Label(float.IsNaN(localVal) ? "-" : localVal.ToString("0.###"), GUILayout.Width(64f));

                string remoteText = "-";
                if (remote)
                {
                    float remoteVal = Preview.GetParamValue(remote, entry.Name);
                    if (!float.IsNaN(remoteVal)) remoteText = remoteVal.ToString("0.###");
                }
                GUILayout.Label(remoteText, GUILayout.Width(64f));
                GUILayout.EndHorizontal();
            }

            GUILayout.EndScrollView();
        }
    }
}
