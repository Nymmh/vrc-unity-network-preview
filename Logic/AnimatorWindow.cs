using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace AvatarNetworkPreview
{
    internal static class AnimatorWindow
    {
        private const BindingFlags INSTANCE_FLAGS = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly Type animatorToolType =
            Type.GetType("UnityEditor.Graphs.AnimatorControllerTool, UnityEditor.Graphs");

        private static readonly MethodInfo findPlayableMethod = typeof(AnimatorController)
            .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(m => m.Name == "FindAnimatorControllerPlayable" && m.GetParameters().Length == 2);

        private static readonly PropertyInfo controllerProperty = animatorToolType?.GetProperty("animatorController", INSTANCE_FLAGS);
        private static readonly FieldInfo previewAnimatorField = animatorToolType?.GetField("m_PreviewAnimator", INSTANCE_FLAGS);
        private static readonly PropertyInfo selectedLayerProperty = animatorToolType?.GetProperty("selectedLayerIndex", INSTANCE_FLAGS);
        private static readonly PropertyInfo isLockedProperty = animatorToolType?.GetProperty("isLocked", INSTANCE_FLAGS);

        public static string OpenForLayer(GameObject selected, string role, int layerIndex)
        {
            var liveOpt = selected ? Preview.GetLayer(selected, role) : null;
            if (!liveOpt.HasValue)
            {
                Debug.LogWarning("Preview layer is no longer running");
                return "Preview layer is no longer running";
            }

            if (animatorToolType == null)
            {
                Debug.LogWarning("Animator window bindings are unavailable on this version");
                return "Animator window bindings are unavailable on this version";
            }

            var layer = liveOpt.Value;
            var baseController = GraphPain.GetBaseController(layer.Controller);
            if (!baseController)
            {
                return "No Controller found on this layer";
            }

            try
            {
                var rawPlayable = findPlayableMethod?.Invoke(null, new object[] { layer.Animator, baseController });
                if (!(rawPlayable is AnimatorControllerPlayable foundPlayable) || !foundPlayable.IsValid() || !foundPlayable.Equals(layer.Playable))
                {
                    return "Could not match the live playable";
                }

                var animatorWindow = EditorWindow.GetWindow(animatorToolType);
                controllerProperty.SetValue(animatorWindow, baseController);
                previewAnimatorField.SetValue(animatorWindow, layer.Animator);
                selectedLayerProperty.SetValue(animatorWindow, layerIndex);
                isLockedProperty.SetValue(animatorWindow, true);

                animatorWindow.Show();
                animatorWindow.Focus();
                animatorWindow.Repaint();
                return null;
            }
            catch (Exception e)
            {
                string errorMessage = $"Error opening Animator window: {e.Message}";
                Debug.LogError(errorMessage);
                return errorMessage;
            }
        }
    }
}
