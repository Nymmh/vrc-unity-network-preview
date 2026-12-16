using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using BlackStartX.GestureManager.Editor.Modules.Vrc3;
using VRC.SDK3.Avatars.Components;
using AnimLayerType = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType;

namespace AvatarNetworkPreview
{
    internal static class GestureManagerBindings
    {
        private const BindingFlags INSTANCE_FLAGS = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        private static readonly FieldInfo memoryCloneField = typeof(ModuleVrc3).GetField("_memoryClone", INSTANCE_FLAGS);
        private static readonly FieldInfo layersField = typeof(ModuleVrc3).GetField("_layers", INSTANCE_FLAGS);
        private static readonly FieldInfo playableGraphField = typeof(ModuleVrc3).GetField("_playableGraph", INSTANCE_FLAGS);
        private static readonly Type layerDataType = typeof(ModuleVrc3).GetNestedType("LayerData", BindingFlags.NonPublic);
        private static readonly FieldInfo playableField = layerDataType?.GetField("Playable", INSTANCE_FLAGS);
        private static readonly FieldInfo weightField = layerDataType?.GetField("Weight", INSTANCE_FLAGS);

        private static readonly MethodInfo defaultControllerMethod = typeof(ModuleVrc3Styles.Data).GetMethod(
            "ControllerOf",
            BindingFlags.Static | BindingFlags.NonPublic);

        public static VRCAvatarDescriptor GetBackupAvatar(ModuleVrc3 module)
        {
            var backup = memoryCloneField?.GetValue(module) as VRCAvatarDescriptor;
            if (!backup || backup.gameObject.activeSelf)
            {
                throw new InvalidOperationException("Reconnect your avatar in Gesture Manager");
            }

            return backup;
        }

        public static PlayableGraph GetPlayableGraph(ModuleVrc3 module)
        {
            var rawGraph = playableGraphField?.GetValue(module);
            if (rawGraph is PlayableGraph graph) return graph;
            return default;
        }

        private static List<VRCAvatarDescriptor.CustomAnimLayer> GetAllLayers(ModuleVrc3 module)
        {
            var list = new List<VRCAvatarDescriptor.CustomAnimLayer>();
            var desc = module.AvatarDescriptor;
            if (!desc) return list;

            if (desc.baseAnimationLayers != null)
            {
                list.AddRange(desc.baseAnimationLayers);
            }

            if (desc.specialAnimationLayers != null)
            {
                list.AddRange(desc.specialAnimationLayers);
            }

            return list;
        }

        public static List<string> GetRoles(ModuleVrc3 module)
        {
            var roles = new List<string>();
            var layersMap = layersField?.GetValue(module) as IDictionary;
            if (layersMap == null) return roles;

            var allLayers = GetAllLayers(module);
            for (int i = 0; i < allLayers.Count; i++)
            {
                var layer = allLayers[i];
                if (layersMap.Contains(layer.type) && (layer.isDefault || layer.animatorController))
                {
                    roles.Add(layer.type.ToString());
                }
            }

            return roles;
        }

        private static RuntimeAnimatorController ResolveController(VRCAvatarDescriptor.CustomAnimLayer layer, AnimLayerType role)
        {
            if (!layer.isDefault) return layer.animatorController;
            return defaultControllerMethod?.Invoke(null, new object[] { role }) as RuntimeAnimatorController;
        }

        public static LiveLayer? GetLayer(ModuleVrc3 module, string roleName)
        {
            if (!Enum.TryParse(roleName, out AnimLayerType role)) return null;

            var layersMap = layersField?.GetValue(module) as IDictionary;
            if (layersMap == null || !layersMap.Contains(role)) return null;

            var layerData = layersMap[role];
            if (layerData == null) return null;

            var rawPlayable = playableField?.GetValue(layerData);
            if (!(rawPlayable is AnimatorControllerPlayable playable) || !playable.IsValid())
            {
                return null;
            }

            var rawWeight = weightField?.GetValue(layerData);
            if (!(rawWeight is AnimatorControllerWeight weight)) return null;

            foreach (var layer in GetAllLayers(module))
            {
                if (layer.type != role) continue;

                var controller = ResolveController(layer, role);
                if (!controller) continue;

                return new LiveLayer
                {
                    Playable = playable,
                    Controller = controller,
                    Weight = weight.Weight,
                    Animator = module.AvatarAnimator
                };
            }

            return null;
        }
    }
}
