using System.Collections.Generic;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;

namespace AvatarNetworkPreview
{
    internal struct LiveLayer
    {
        public AnimatorControllerPlayable Playable;
        public RuntimeAnimatorController Controller;
        public float Weight;
        public Animator Animator;
    }

    internal struct ParamData
    {
        public string Name;
        public bool IsSynced;
    }

    internal struct PlaybackState
    {
        public int StateHash;
        public float NormalizedTime;
        public bool IsLooping;
        public int NextStateHash;
        public float TransitionProgress;
        public bool InTransition;
    }

    internal class GraphNode
    {
        public GUIContent Content;
        public Vector2 Position;
        public Vector2 Size;
        public int ChildMachineIdx = -1;
        public bool IsSubMachine;
        public bool IsBlendTree;
        public Color? BaseColor;
        public HashSet<int> StateHashes = new HashSet<int>();
        public BlendTree Tree;
        public BlendTreeType ParentBlendType;
        public float Threshold;
        public Vector2 BlendPos;
        public string DirectParam;
        public float Weight;
        public List<GraphNode> Children = new List<GraphNode>();
    }

    internal class GraphEdge
    {
        public GraphNode Source;
        public GraphNode Destination;
        public bool HasReverse;
    }

    internal class MachineLayout
    {
        public string Path;
        public int ParentIdx = -1;
        public bool IsBlendTree;
        public GraphNode BlendRoot;
        public HashSet<int> OwnerHashes = new HashSet<int>();
        public List<GraphNode> Nodes = new List<GraphNode>();
        public List<GraphEdge> Edges = new List<GraphEdge>();
        public Rect Bounds;
    }
}
