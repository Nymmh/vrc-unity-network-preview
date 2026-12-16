using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AvatarNetworkPreview
{
    internal class GraphPain
    {
        private const float MIN_NODE_WIDTH = 146f;
        private const float MAX_NODE_WIDTH = 240f;
        private const float MIN_NODE_HEIGHT = 40f;
        private const float SUB_MACHINE_CAP = 16f;
        private const float NODE_PAD_X = 10f;
        private const float NODE_PAD_Y = 8f;
        private const float CANVAS_PADDING = 24f;
        private const float MIN_FIT_SCALE = 0.025f;
        private const float MAX_FIT_SCALE = 1.25f;
        private const float MIN_ZOOM = 0.25f;
        private const float MAX_ZOOM = 15f;
        private const float ZOOM_STEP = 1.12f;
        private const float BIDIR_EDGE_OFFSET = 7f;

        private static GUIStyle labelStyle;
        private AnimatorController cachedController;
        private int cachedLayer = -1;
        private List<MachineLayout> machines = new List<MachineLayout>();
        private Dictionary<int, string> stateNamesByHash = new Dictionary<int, string>();
        private string[] layerNames;
        private string[] machinePaths;

        public string[] GetLayerNames() => layerNames;
        public string[] GetMachinePaths() => machinePaths;

        public int GetParentMachine(int machineIdx)
        {
            if (machineIdx < 0 || machineIdx >= machines.Count) return -1;
            return machines[machineIdx].ParentIdx;
        }

        public static AnimatorController GetBaseController(RuntimeAnimatorController controller)
        {
            if (controller is AnimatorOverrideController overrideCtrl)
            {
                controller = overrideCtrl.runtimeAnimatorController;
            }
            return controller as AnimatorController;
        }

        public bool SyncLayout(LiveLayer live, int layerIndex, out bool layoutChanged)
        {
            layoutChanged = false;
            var controller = GetBaseController(live.Controller);
            int layerCount = live.Playable.GetLayerCount();

            if (!controller || layerCount < 1)
            {
                cachedController = null;
                cachedLayer = -1;
                layerNames = new string[0];
                machinePaths = new string[0];
                machines.Clear();
                return false;
            }

            if (controller != cachedController || layerNames == null || layerNames.Length != layerCount)
            {
                layerNames = new string[layerCount];
                for (int i = 0; i < layerCount; i++)
                {
                    layerNames[i] = live.Playable.GetLayerName(i);
                }
            }

            int clampedLayer = Mathf.Clamp(layerIndex, 0, layerCount - 1);
            if (controller != cachedController || cachedLayer != clampedLayer)
            {
                layoutChanged = cachedController != null;
                RebuildLayout(controller, clampedLayer);
            }

            return true;
        }

        public bool Draw(LiveLayer live, int layerIndex, ref int machineIndex, ref float zoom, ref Vector2 pan)
        {
            if (!SyncLayout(live, layerIndex, out _))
            {
                EditorGUILayout.HelpBox("No state machine on this controller", MessageType.Info);
                return false;
            }

            if (machines.Count == 0)
            {
                GUILayout.Label("No state machine on this layer");
                return false;
            }

            int activeLayer = Mathf.Clamp(layerIndex, 0, layerNames.Length - 1);
            int activeMachine = Mathf.Clamp(machineIndex, 0, machines.Count - 1);

            var currentState = live.Playable.GetCurrentAnimatorStateInfo(activeLayer);
            var inTransition = live.Playable.IsInTransition(activeLayer);
            var playback = new PlaybackState
            {
                StateHash = currentState.fullPathHash,
                NormalizedTime = currentState.normalizedTime,
                IsLooping = currentState.loop,
                InTransition = inTransition,
                NextStateHash = inTransition ? live.Playable.GetNextAnimatorStateInfo(activeLayer).fullPathHash : 0,
                TransitionProgress = inTransition ? live.Playable.GetAnimatorTransitionInfo(activeLayer).normalizedTime : 0f
            };

            var machine = machines[activeMachine];
            var canvas = GUILayoutUtility.GetRect(40f, 80f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            EditorGUI.DrawRect(canvas, ColorsHelper.BG_COLOR);

            GUI.BeginGroup(canvas);
            bool interacted = DrawCanvas(new Rect(Vector2.zero, canvas.size), live, machine, playback, ref machineIndex, ref zoom, ref pan);
            GUI.EndGroup();

            string currentName = GetStateName(playback.StateHash);
            if (playback.InTransition)
            {
                string progressLabel = $"{currentName} -> {GetStateName(playback.NextStateHash)}   {playback.TransitionProgress:P0}";
                EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(), Mathf.Clamp01(playback.TransitionProgress), progressLabel);
            }
            else
            {
                GUILayout.Label(currentName, EditorStyles.miniLabel);
            }

            return interacted;
        }

        private string GetStateName(int hash)
        {
            if (stateNamesByHash.TryGetValue(hash, out var stateName)) return stateName;
            return hash == 0 ? "Waiting..." : hash.ToString();
        }

        private void RebuildLayout(AnimatorController controller, int layerIndex)
        {
            cachedController = controller;
            cachedLayer = layerIndex;
            machines.Clear();
            stateNamesByHash.Clear();

            var layers = controller.layers;
            int sourceLayerIdx = layerIndex;
            int guard = 0;
            while (sourceLayerIdx >= 0 && sourceLayerIdx < layers.Length && layers[sourceLayerIdx].syncedLayerIndex >= 0 && guard < layers.Length)
            {
                sourceLayerIdx = layers[sourceLayerIdx].syncedLayerIndex;
                guard++;
            }

            if (sourceLayerIdx >= 0 && sourceLayerIdx < layers.Length && layers[sourceLayerIdx].stateMachine)
            {
                BuildMachine(
                    layers[sourceLayerIdx].stateMachine,
                    "",
                    layerNames[layerIndex],
                    null,
                    -1,
                    null,
                    layers[sourceLayerIdx].name);
            }

            machinePaths = machines.Select(m => m.Path).ToArray();
        }

        private static GraphNode AddNode(MachineLayout layout, string label, Vector2 position, Color? baseColor = null, bool isSubMachine = false)
        {
            var style = GetNodeLabelStyle(1f);
            float padX = isSubMachine ? NODE_PAD_X + SUB_MACHINE_CAP : NODE_PAD_X;
            string wrapped = WrapWordHelper.Format(label, style, MAX_NODE_WIDTH - padX * 2f);
            var content = new GUIContent(wrapped, label);
            var textSize = style.CalcSize(content);

            float w = Mathf.Clamp(textSize.x + padX * 2f, MIN_NODE_WIDTH, MAX_NODE_WIDTH);
            float h = Mathf.Max(MIN_NODE_HEIGHT, textSize.y + NODE_PAD_Y * 2f);

            var node = new GraphNode
            {
                Content = content,
                Position = position,
                Size = new Vector2(w, h),
                IsSubMachine = isSubMachine,
                BaseColor = baseColor
            };
            layout.Nodes.Add(node);
            return node;
        }

        private static void MapDescendants(AnimatorStateMachine sm, Dictionary<Object, GraphNode> lookup, GraphNode owner)
        {
            foreach (var st in sm.states)
            {
                if (st.state) lookup[st.state] = owner;
            }

            foreach (var sub in sm.stateMachines)
            {
                if (!sub.stateMachine) continue;
                lookup[sub.stateMachine] = owner;
                MapDescendants(sub.stateMachine, lookup, owner);
            }
        }

        private static void AddLink(
            MachineLayout layout,
            Dictionary<Object, GraphNode> lookup,
            GraphNode source,
            Object destination,
            GraphNode exitNode,
            bool isExit,
            GraphNode upNode = null,
            bool skipSelf = false)
        {
            GraphNode targetNode = exitNode;
            if (!isExit)
            {
                if (!destination) return;
                if (!lookup.TryGetValue(destination, out targetNode))
                {
                    if (upNode == null) return;
                    targetNode = upNode;
                }
            }

            if (skipSelf && targetNode == source) return;
            if (layout.Edges.Any(e => e.Source == source && e.Destination == targetNode)) return;

            var edge = new GraphEdge { Source = source, Destination = targetNode };
            if (source != targetNode)
            {
                for (int i = 0; i < layout.Edges.Count; i++)
                {
                    var other = layout.Edges[i];
                    if (other.Source == targetNode && other.Destination == source)
                    {
                        other.HasReverse = true;
                        edge.HasReverse = true;
                        break;
                    }
                }
            }

            layout.Edges.Add(edge);
        }

        private static void HandleTransitions(
            MachineLayout layout,
            Dictionary<Object, GraphNode> lookup,
            GraphNode source,
            AnimatorTransitionBase[] transitions,
            GraphNode exitNode,
            GraphNode upNode = null,
            bool skipSelf = false)
        {
            if (transitions == null) return;

            for (int i = 0; i < transitions.Length; i++)
            {
                var tr = transitions[i];
                if (!tr) continue;

                Object dest = tr.destinationState ? (Object)tr.destinationState : tr.destinationStateMachine;
                AddLink(layout, lookup, source, dest, exitNode, tr.isExit, upNode, skipSelf);
            }
        }

        private static void CollectSubMachineTransitions(
            MachineLayout layout,
            Dictionary<Object, GraphNode> lookup,
            AnimatorStateMachine sm,
            GraphNode subNode,
            GraphNode exitNode,
            GraphNode upNode)
        {
            foreach (var st in sm.states)
            {
                if (!st.state) continue;

                foreach (var tr in st.state.transitions)
                {
                    if (!tr || tr.isExit) continue;
                    Object dest = tr.destinationState ? (Object)tr.destinationState : tr.destinationStateMachine;
                    AddLink(layout, lookup, subNode, dest, exitNode, false, upNode, true);
                }
            }

            foreach (var sub in sm.stateMachines)
            {
                if (sub.stateMachine)
                {
                    CollectSubMachineTransitions(layout, lookup, sub.stateMachine, subNode, exitNode, upNode);
                }
            }
        }

        private int BuildMachine(
            AnimatorStateMachine sm,
            string path,
            string layerName,
            GraphNode parentNode,
            int parentIdx,
            AnimatorStateMachine parentSm,
            string syncedName)
        {
            var layout = new MachineLayout
            {
                Path = path.Length == 0 ? "Root" : path.TrimStart('.').Replace(".", " / "),
                ParentIdx = parentIdx
            };

            int myIdx = machines.Count;
            machines.Add(layout);

            var lookup = new Dictionary<Object, GraphNode>();
            var entryNode = AddNode(layout, "Entry", sm.entryPosition, ColorsHelper.ENTRY_NODE_COLOR);
            var anyNode = AddNode(layout, "Any State", sm.anyStatePosition, ColorsHelper.ANY_STATE_COLOR);
            var exitNode = AddNode(layout, "Exit", sm.exitPosition, ColorsHelper.EXIT_NODE_COLOR);

            GraphNode upNode = null;
            if (parentIdx >= 0 && parentSm)
            {
                string upName = parentIdx == 0 ? layerName : parentSm.name;
                upNode = AddNode(layout, "(Up) " + upName, sm.parentStateMachinePosition, ColorsHelper.SUB_MACHINE_COLOR, true);
                upNode.ChildMachineIdx = parentIdx;
                lookup[parentSm] = upNode;
            }

            var states = sm.states;
            for (int i = 0; i < states.Length; i++)
            {
                var st = states[i];
                if (!st.state) continue;

                Color? col = st.state == sm.defaultState ? (Color?)ColorsHelper.DEFAULT_STATE_COLOR : null;
                var node = AddNode(layout, st.state.name, st.position, col);
                lookup[st.state] = node;

                string rel = path + "." + st.state.name;
                string displayName = rel.Substring(1);

                int mainHash = Animator.StringToHash(layerName + rel);
                node.StateHashes.Add(mainHash);
                stateNamesByHash[mainHash] = displayName;

                if (syncedName != layerName)
                {
                    int syncedHash = Animator.StringToHash(syncedName + rel);
                    node.StateHashes.Add(syncedHash);
                    stateNamesByHash[syncedHash] = displayName;
                }

                if (st.state.motion is BlendTree bt)
                {
                    node.IsBlendTree = true;
                    node.Content.tooltip = $"{st.state.name} (BlendTree)";
                    string btPath = string.IsNullOrEmpty(path) ? st.state.name : $"{path.TrimStart('.').Replace(".", " / ")} / {st.state.name}";
                    var btLayout = BlendTreeHelper.BuildLayout(bt, btPath, myIdx, node.StateHashes, GetNodeLabelStyle(1f));
                    node.ChildMachineIdx = machines.Count;
                    machines.Add(btLayout);
                }
            }

            var subMachines = sm.stateMachines;
            for (int i = 0; i < subMachines.Length; i++)
            {
                var sub = subMachines[i];
                if (!sub.stateMachine) continue;

                var node = AddNode(layout, sub.stateMachine.name, sub.position, ColorsHelper.SUB_MACHINE_COLOR, true);
                lookup[sub.stateMachine] = node;
                MapDescendants(sub.stateMachine, lookup, node);

                node.ChildMachineIdx = BuildMachine(
                    sub.stateMachine,
                    $"{path}.{sub.stateMachine.name}",
                    layerName,
                    node,
                    myIdx,
                    sm,
                    syncedName);
            }

            if (parentNode != null)
            {
                foreach (var n in layout.Nodes)
                {
                    parentNode.StateHashes.UnionWith(n.StateHashes);
                }
            }

            AddLink(layout, lookup, entryNode, sm.defaultState, exitNode, false, upNode);
            HandleTransitions(layout, lookup, entryNode, sm.entryTransitions, exitNode, upNode);
            HandleTransitions(layout, lookup, anyNode, sm.anyStateTransitions, exitNode, upNode);

            foreach (var st in states)
            {
                if (st.state)
                {
                    HandleTransitions(layout, lookup, lookup[st.state], st.state.transitions, exitNode, upNode);
                }
            }

            foreach (var sub in subMachines)
            {
                if (!sub.stateMachine) continue;

                var subNode = lookup[sub.stateMachine];
                HandleTransitions(layout, lookup, subNode, sm.GetStateMachineTransitions(sub.stateMachine), exitNode, upNode, true);
                CollectSubMachineTransitions(layout, lookup, sub.stateMachine, subNode, exitNode, upNode);
            }

            float minX = float.MaxValue;
            float minY = float.MaxValue;
            float maxX = float.MinValue;
            float maxY = float.MinValue;

            for (int i = 0; i < layout.Nodes.Count; i++)
            {
                var n = layout.Nodes[i];
                if (n.Position.x < minX) minX = n.Position.x;
                if (n.Position.y < minY) minY = n.Position.y;
                if (n.Position.x + n.Size.x > maxX) maxX = n.Position.x + n.Size.x;
                if (n.Position.y + n.Size.y > maxY) maxY = n.Position.y + n.Size.y;
            }

            layout.Bounds = Rect.MinMaxRect(minX, minY, maxX, maxY);
            return myIdx;
        }

        private bool DrawCanvas(Rect area, LiveLayer live, MachineLayout machine, PlaybackState playback, ref int machineIndex, ref float zoom, ref Vector2 pan)
        {
            float boundsW = Mathf.Max(1f, machine.Bounds.width);
            float boundsH = Mathf.Max(1f, machine.Bounds.height);
            float fitScale = Mathf.Clamp(
                Mathf.Min((area.width - CANVAS_PADDING) / boundsW, (area.height - CANVAS_PADDING) / boundsH),
                MIN_FIT_SCALE,
                MAX_FIT_SCALE);

            bool dirty = HandleCanvasInput(area, ref zoom, ref pan);

            float scale = fitScale * zoom;
            Vector2 origin = area.center + pan - machine.Bounds.center * scale;

            if (machine.IsBlendTree)
            {
                if (machine.BlendRoot != null)
                {
                    BlendTreeHelper.UpdateWeights(machine.BlendRoot, live, 1f);
                    BlendTreeHelper.Draw(machine, live, playback, origin, scale, GetNodeLabelStyle(scale));
                }
                return dirty;
            }

            if (Event.current.type == EventType.Repaint)
            {
                DrawEdges(machine, playback, origin, scale);
            }

            if (DrawNodes(area, machine, playback, origin, scale, ref machineIndex, ref zoom, ref pan))
            {
                dirty = true;
            }

            return dirty;
        }

        private static bool HandleCanvasInput(Rect area, ref float zoom, ref Vector2 pan)
        {
            var evt = Event.current;
            if (!area.Contains(evt.mousePosition)) return false;

            if (evt.type == EventType.ScrollWheel)
            {
                float oldZoom = zoom;
                Vector2 mouseFromCenter = evt.mousePosition - area.center;
                Vector2 before = (mouseFromCenter - pan) / oldZoom;

                if (evt.delta.y < 0) zoom *= ZOOM_STEP;
                else if (evt.delta.y > 0) zoom /= ZOOM_STEP;
                zoom = Mathf.Clamp(zoom, MIN_ZOOM, MAX_ZOOM);

                pan = mouseFromCenter - before * zoom;
                evt.Use();
                return true;
            }

            if (evt.type == EventType.MouseDrag && (evt.button == 0 || evt.button == 2))
            {
                pan += evt.delta;
                evt.Use();
                return true;
            }

            return false;
        }

        private static void DrawEdges(MachineLayout machine, PlaybackState playback, Vector2 origin, float scale)
        {
            var previousColor = Handles.color;

            for (int i = 0; i < machine.Edges.Count; i++)
            {
                var edge = machine.Edges[i];
                var fromRect = new Rect(origin + edge.Source.Position * scale, edge.Source.Size * scale);
                var toRect = new Rect(origin + edge.Destination.Position * scale, edge.Destination.Size * scale);

                bool isActive = playback.InTransition
                    && edge.Source.StateHashes.Contains(playback.StateHash)
                    && edge.Destination.StateHashes.Contains(playback.NextStateHash);

                Handles.color = isActive ? Color.cyan : ColorsHelper.IDLE_EDGE_COLOR;

                if (edge.Source == edge.Destination)
                {
                    var corner = new Vector2(fromRect.xMax - 4f, fromRect.y);
                    Handles.DrawAAPolyLine(
                        2f,
                        corner,
                        corner + new Vector2(0f, -9f),
                        corner + new Vector2(12f, -9f),
                        corner + new Vector2(12f, 6f),
                        corner + new Vector2(4f, 6f));
                    continue;
                }

                var start = fromRect.center;
                var end = toRect.center;
                var diff = end - start;
                if (diff.magnitude < 1f) continue;

                var dir = diff.normalized;
                var normal = new Vector2(-dir.y, dir.x);
                if (edge.HasReverse)
                {
                    var shift = normal * Mathf.Clamp(BIDIR_EDGE_OFFSET * scale, 5f, 10f);
                    start += shift;
                    end += shift;
                }

                Handles.DrawAAPolyLine(isActive ? 3f : 1.5f, start, end);

                var mid = (start + end) * 0.5f;
                var perp = normal * 4f;
                Handles.DrawAAConvexPolygon(mid + dir * 5f, mid - dir * 4f + perp, mid - dir * 4f - perp);
            }

            Handles.color = previousColor;
        }

        private static GUIStyle GetNodeLabelStyle(float scale)
        {
            if (labelStyle == null)
            {
                labelStyle = new GUIStyle(EditorStyles.whiteMiniLabel);
                labelStyle.alignment = TextAnchor.MiddleCenter;
                labelStyle.clipping = TextClipping.Clip;
                labelStyle.wordWrap = true;
                labelStyle.padding = new RectOffset(4, 4, 2, 2);
                labelStyle.normal.textColor = Color.white;
                labelStyle.hover.textColor = Color.white;
                labelStyle.active.textColor = Color.white;
                labelStyle.focused.textColor = Color.white;
            }

            labelStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(14f * scale), 8, 16);
            return labelStyle;
        }

        private static bool DrawNodes(Rect area, MachineLayout machine, PlaybackState playback, Vector2 origin, float scale, ref int machineIndex, ref float zoom, ref Vector2 pan)
        {
            var style = GetNodeLabelStyle(scale);
            var evt = Event.current;
            bool dirty = false;

            for (int i = 0; i < machine.Nodes.Count; i++)
            {
                var node = machine.Nodes[i];
                var rect = new Rect(origin + node.Position * scale, node.Size * scale);
                bool isCurrent = node.StateHashes.Contains(playback.StateHash);
                bool isNext = playback.InTransition && node.StateHashes.Contains(playback.NextStateHash);

                var fillColor = isCurrent ? ColorsHelper.ACTIVE_NODE_COLOR : isNext ? ColorsHelper.NEXT_NODE_COLOR : node.BaseColor ?? ColorsHelper.IDLE_NODE_COLOR;
                float hexCap = node.IsSubMachine ? Mathf.Min(rect.height * 0.36f, SUB_MACHINE_CAP * scale) : 0f;

                if (evt.type == EventType.Repaint)
                {
                    if (node.IsSubMachine)
                    {
                        var topL = new Vector3(rect.x + hexCap, rect.y);
                        var topR = new Vector3(rect.xMax - hexCap, rect.y);
                        var midR = new Vector3(rect.xMax, rect.center.y);
                        var botR = new Vector3(rect.xMax - hexCap, rect.yMax);
                        var botL = new Vector3(rect.x + hexCap, rect.yMax);
                        var midL = new Vector3(rect.x, rect.center.y);

                        var prev = Handles.color;
                        Handles.color = fillColor;
                        Handles.DrawAAConvexPolygon(topL, topR, midR, botR, botL, midL);
                        Handles.color = prev;
                    }
                    else
                    {
                        EditorGUI.DrawRect(rect, fillColor);
                        if (node.IsBlendTree)
                        {
                            EditorGUI.DrawRect(new Rect(rect.x, rect.y, 4f, rect.height), ColorsHelper.BLEND_BAR_COLOR);
                        }
                    }
                }

                var textRect = node.IsSubMachine
                    ? new Rect(rect.x + hexCap * 0.6f, rect.y, rect.width - hexCap * 1.2f, rect.height)
                    : rect;
                GUI.Label(textRect, node.Content, style);

                if (isCurrent || isNext)
                {
                    float progress = isNext
                        ? Mathf.Clamp01(playback.TransitionProgress)
                        : (playback.IsLooping ? Mathf.Repeat(playback.NormalizedTime, 1f) : Mathf.Clamp01(playback.NormalizedTime));

                    float barWidth = Mathf.Max(0f, rect.width - hexCap * 2f);
                    EditorGUI.DrawRect(new Rect(rect.x + hexCap, rect.yMax - 3f, barWidth * progress, 3f), Color.white);
                }
            }

            if (evt.type == EventType.MouseDown && evt.button == 0 && evt.clickCount == 2 && area.Contains(evt.mousePosition))
            {
                for (int i = machine.Nodes.Count - 1; i >= 0; i--)
                {
                    var node = machine.Nodes[i];
                    if (node.ChildMachineIdx < 0) continue;

                    var rect = new Rect(origin + node.Position * scale, node.Size * scale);
                    if (rect.Contains(evt.mousePosition))
                    {
                        machineIndex = node.ChildMachineIdx;
                        zoom = 1f;
                        pan = Vector2.zero;
                        evt.Use();
                        dirty = true;
                        break;
                    }
                }
            }

            return dirty;
        }
    }
}
