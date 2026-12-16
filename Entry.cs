using UnityEditor;
using UnityEngine;

namespace AvatarNetworkPreview
{
    [InitializeOnLoad]
    public static class Entry
    {
        private const string WINDOW_TITLE = "Avatar Network Preview";
        private static readonly Vector2 MIN_WINDOW_SIZE = new Vector2(590f, 380f);

        static Entry()
        {
            EditorApplication.update += Preview.Update;
            EditorApplication.playModeStateChanged += HandlePlayModeChange;
            AssemblyReloadEvents.beforeAssemblyReload += Preview.Stop;
            EditorApplication.quitting += Preview.Stop;
        }

        private static void HandlePlayModeChange(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                Preview.Stop();
            }
        }

        [MenuItem("Tools/Nymh/Avatar Network Preview")]
        private static void OpenWindow()
        {
            var window = EditorWindow.GetWindow<CompareWindow>(WINDOW_TITLE);
            window.minSize = MIN_WINDOW_SIZE;
        }
    }
}
