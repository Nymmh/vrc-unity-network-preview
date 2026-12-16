using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace AvatarNetworkPreview
{
    internal static class BlendTreeHelper
    {
        private const float MIN_BOX_WIDTH = 190f;
        private const float MAX_BOX_WIDTH = 240f;
        private const float MIN_BOX_HEIGHT = 48f;
        private const float COL_GAP = 72f;
        private const float ROW_GAP = 16f;
        private const float PAD_X = 10f;

        private static GUIStyle subLabelStyle;

        public static MachineLayout BuildLayout(BlendTree rootTree, string label, int parentIdx, HashSet<int> ownerHashes, GUIStyle baseStyle)
        {
            var layout = new MachineLayout
            {
                Path = label + " (BlendTree)",
                ParentIdx = parentIdx,
                IsBlendTree = true
            };
            layout.OwnerHashes.UnionWith(ownerHashes);

            layout.BlendRoot = WalkTree(layout, rootTree, 0f, 0f, baseStyle, out _);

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
            return layout;
        }

        private static GraphNode AddBox(MachineLayout layout, string title, float x, float y, GUIStyle style)
        {
            string wrapped = WrapWordHelper.Format(title, style, MAX_BOX_WIDTH - PAD_X * 2f);
            var content = new GUIContent(wrapped, title);
            var size = style.CalcSize(content);

            var box = new GraphNode
            {
                Content = content,
                Position = new Vector2(x, y),
                Size = new Vector2(
                    Mathf.Clamp(size.x + PAD_X * 2f, MIN_BOX_WIDTH, MAX_BOX_WIDTH),
                    Mathf.Max(MIN_BOX_HEIGHT, size.y + 24f))
            };
            layout.Nodes.Add(box);
            return box;
        }

        private static GraphNode WalkTree(MachineLayout layout, BlendTree bt, float x, float topY, GUIStyle style, out float totalHeight)
        {
            string name = string.IsNullOrEmpty(bt.name) ? "Blend Tree" : bt.name;
            var box = AddBox(layout, name, x, topY, style);
            box.Tree = bt;

            var children = bt.children;
            if (children == null || children.Length == 0)
            {
                totalHeight = box.Size.y;
                return box;
            }

            float nextX = x + box.Size.x + COL_GAP;
            float currentY = topY;

            for (int i = 0; i < children.Length; i++)
            {
                var c = children[i];
                GraphNode childNode;
                float childHeight;

                if (c.motion is BlendTree subTree)
                {
                    childNode = WalkTree(layout, subTree, nextX, currentY, style, out childHeight);
                }
                else
                {
                    string clipName = c.motion ? c.motion.name : "(Empty)";
                    childNode = AddBox(layout, clipName, nextX, currentY, style);
                    childHeight = childNode.Size.y;
                }

                childNode.ParentBlendType = bt.blendType;
                childNode.Threshold = c.threshold;
                childNode.BlendPos = c.position;
                childNode.DirectParam = c.directBlendParameter;

                box.Children.Add(childNode);
                layout.Edges.Add(new GraphEdge { Source = box, Destination = childNode });
                currentY += childHeight + ROW_GAP;
            }

            totalHeight = Mathf.Max(box.Size.y, currentY - ROW_GAP - topY);
            box.Position = new Vector2(x, topY + (totalHeight - box.Size.y) * 0.5f);
            return box;
        }

        private static float GetParamValue(LiveLayer live, string paramName)
        {
            if (string.IsNullOrEmpty(paramName)) return 0f;
            return live.Playable.GetFloat(paramName);
        }

        private static void SetThresholdWeight(List<GraphNode> children, float threshold, float weight)
        {
            for (int i = 0; i < children.Count; i++)
            {
                if (Mathf.Approximately(children[i].Threshold, threshold))
                {
                    children[i].Weight = weight;
                }
            }
        }

        public static void UpdateWeights(GraphNode node, LiveLayer live, float parentWeight)
        {
            node.Weight = parentWeight;
            var bt = node.Tree;
            if (!bt || node.Children.Count == 0) return;

            for (int i = 0; i < node.Children.Count; i++)
            {
                node.Children[i].Weight = 0f;
            }

            if (bt.blendType == BlendTreeType.Direct)
            {
                for (int i = 0; i < node.Children.Count; i++)
                {
                    var c = node.Children[i];
                    c.Weight = GetParamValue(live, c.DirectParam);
                }
            }
            else if (bt.blendType == BlendTreeType.Simple1D)
            {
                float currentVal = GetParamValue(live, bt.blendParameter);
                var sorted = node.Children.OrderBy(c => c.Threshold).ToList();
                float minT = sorted[0].Threshold;
                float maxT = sorted[sorted.Count - 1].Threshold;

                if (Mathf.Approximately(minT, maxT) || currentVal <= minT)
                {
                    SetThresholdWeight(sorted, minT, 1f);
                }
                else if (currentVal >= maxT)
                {
                    SetThresholdWeight(sorted, maxT, 1f);
                }
                else
                {
                    for (int i = 0; i < sorted.Count - 1; i++)
                    {
                        float t0 = sorted[i].Threshold;
                        float t1 = sorted[i + 1].Threshold;
                        if (Mathf.Approximately(t0, t1)) continue;
                        
                        if (currentVal >= t0 && currentVal <= t1)
                        {
                            float frac = (currentVal - t0) / (t1 - t0);
                            SetThresholdWeight(sorted, t0, 1f - frac);
                            SetThresholdWeight(sorted, t1, frac);
                            break;
                        }
                    }
                }
            }
            else
            {
                var pos = new Vector2(GetParamValue(live, bt.blendParameter), GetParamValue(live, bt.blendParameterY));
                float total = 0f;

                for (int i = 0; i < node.Children.Count; i++)
                {
                    var c = node.Children[i];
                    c.Weight = 1f / (Vector2.Distance(pos, c.BlendPos) + 0.05f);
                    total += c.Weight;
                }

                if (total > 0f)
                {
                    for (int i = 0; i < node.Children.Count; i++)
                    {
                        node.Children[i].Weight /= total;
                    }
                }
            }

            for (int i = 0; i < node.Children.Count; i++)
            {
                var c = node.Children[i];
                c.Weight *= parentWeight;
                if (c.Tree != null)
                {
                    UpdateWeights(c, live, Mathf.Clamp01(c.Weight));
                }
            }
        }

        public static void Draw(MachineLayout machine, LiveLayer live, PlaybackState playback, Vector2 origin, float scale, GUIStyle labelStyle)
        {
            if (Event.current.type == EventType.Repaint)
            {
                for (int i = 0; i < machine.Edges.Count; i++)
                {
                    var edge = machine.Edges[i];
                    var fromRect = new Rect(origin + edge.Source.Position * scale, edge.Source.Size * scale);
                    var toRect = new Rect(origin + edge.Destination.Position * scale, edge.Destination.Size * scale);

                    float w = Mathf.Clamp01(edge.Destination.Weight);
                    var lineColor = Color.Lerp(ColorsHelper.IDLE_EDGE_COLOR, ColorsHelper.BLEND_BAR_COLOR, w);
                    float lineWidth = Mathf.Lerp(1.5f, 3.5f, w);

                    var startPos = new Vector3(fromRect.xMax, fromRect.center.y);
                    var endPos = new Vector3(toRect.x, toRect.center.y);
                    float tan = (endPos.x - startPos.x) * 0.5f;
                    Handles.DrawBezier(startPos, endPos, startPos + Vector3.right * tan, endPos - Vector3.right * tan, lineColor, null, lineWidth);
                }
            }

            if (subLabelStyle == null)
            {
                subLabelStyle = new GUIStyle(EditorStyles.whiteMiniLabel);
                subLabelStyle.alignment = TextAnchor.LowerCenter;
                subLabelStyle.clipping = TextClipping.Clip;
                subLabelStyle.padding = new RectOffset(4, 4, 0, 2);
                subLabelStyle.normal.textColor = ColorsHelper.BLEND_SUB_TEXT_COLOR;
            }
            subLabelStyle.fontSize = Mathf.Clamp(Mathf.RoundToInt(10f * scale), 7, 12);

            bool stateActive = machine.OwnerHashes.Contains(playback.StateHash);
            bool stateNext = playback.InTransition && machine.OwnerHashes.Contains(playback.NextStateHash);

            for (int i = 0; i < machine.Nodes.Count; i++)
            {
                var node = machine.Nodes[i];
                var rect = new Rect(origin + node.Position * scale, node.Size * scale);
                float w = Mathf.Clamp01(node.Weight);

                Color fillColor;
                if (node == machine.BlendRoot)
                {
                    fillColor = stateActive ? ColorsHelper.ACTIVE_NODE_COLOR : stateNext ? ColorsHelper.NEXT_NODE_COLOR : ColorsHelper.BLEND_TREE_COLOR;
                }
                else if (node.Tree != null)
                {
                    fillColor = Color.Lerp(ColorsHelper.BLEND_TREE_COLOR, ColorsHelper.NEXT_NODE_COLOR, w * 0.55f);
                }
                else
                {
                    fillColor = Color.Lerp(ColorsHelper.IDLE_NODE_COLOR, ColorsHelper.NEXT_NODE_COLOR, w * 0.65f);
                }

                EditorGUI.DrawRect(rect, fillColor);

                float subH = Mathf.Clamp(15f * scale, 10f, 17f);
                GUI.Label(new Rect(rect.x, rect.y, rect.width, Mathf.Max(0f, rect.height - subH - 2f)), node.Content, labelStyle);

                string subText = FormatSubLabel(node, live, w);
                GUI.Label(new Rect(rect.x, rect.yMax - subH - 4f, rect.width, subH), subText, subLabelStyle);

                if (node != machine.BlendRoot && w > 0.01f)
                {
                    EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 4f, rect.width * w, 4f), ColorsHelper.BLEND_BAR_COLOR);
                }
                else if (node == machine.BlendRoot && (stateActive || stateNext))
                {
                    float progress = stateNext
                        ? Mathf.Clamp01(playback.TransitionProgress)
                        : (playback.IsLooping ? Mathf.Repeat(playback.NormalizedTime, 1f) : Mathf.Clamp01(playback.NormalizedTime));
                    EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 3f, rect.width * progress, 3f), Color.white);
                }
            }
        }

        private static string FormatSubLabel(GraphNode node, LiveLayer live, float clampedWeight)
        {
            if (node.Tree != null)
            {
                var bt = node.Tree;
                if (bt.blendType == BlendTreeType.Direct) return "Direct";
                if (bt.blendType == BlendTreeType.Simple1D)
                {
                    if (string.IsNullOrEmpty(bt.blendParameter)) return "1D";
                    return $"{bt.blendParameter}: {GetParamValue(live, bt.blendParameter):0.##}";
                }
                return $"{bt.blendParameter}: {GetParamValue(live, bt.blendParameter):0.##} | {bt.blendParameterY}: {GetParamValue(live, bt.blendParameterY):0.##}";
            }

            if (node.ParentBlendType == BlendTreeType.Direct)
            {
                if (string.IsNullOrEmpty(node.DirectParam)) return "(No param)";
                return $"{node.DirectParam}: {node.Weight:0.##}";
            }

            if (node.ParentBlendType == BlendTreeType.Simple1D)
            {
                return $"{node.Threshold:0.##} ({clampedWeight:P0})";
            }

            return $"({node.BlendPos.x:0.##}, {node.BlendPos.y:0.##}) ({clampedWeight:P0})";
        }
    }
}
