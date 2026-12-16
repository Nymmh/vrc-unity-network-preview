using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using BlackStartX.GestureManager.Editor.Modules.Vrc3;
using BlackStartX.GestureManager.Modules;
using VRC.SDK3.Avatars.ScriptableObjects;
using GestureManagerComponent = BlackStartX.GestureManager.GestureManager;
using UnityObject = UnityEngine.Object;

namespace AvatarNetworkPreview
{
    internal static class Preview
    {
        private class RemoteClone
        {
            public GameObject Avatar;
            public ModuleVrc3 Module;
            public bool Connected;
            public int Slot;
            public Dictionary<string, float> LastSeenValues = new Dictionary<string, float>();
            public List<QueuedParam> PendingChanges = new List<QueuedParam>();
        }

        private struct QueuedParam
        {
            public string Name;
            public float Value;
            public double DueTime;
        }

        private const float SPAWN_OFFSET = 1.5f;

        private static List<RemoteClone> remotes = new List<RemoteClone>();
        private static List<GameObject> cloneAvatars = new List<GameObject>();
        private static GestureManagerComponent source;
        private static ModuleVrc3 boundSource;
        private static int delayMs;
        private static int nextCloneId;

        public static List<GameObject> GetClones() => cloneAvatars;
        public static GameObject GetLocalAvatar() => GetActiveModule(source)?.Avatar;
        public static GestureManagerComponent GetSource() => source;

        public static void SetSource(GestureManagerComponent value)
        {
            if (source == value) return;
            Stop();
            source = value;
            boundSource = GetActiveModule(source);
        }

        public static int GetDelayMs() => delayMs;

        public static void SetDelayMs(int value)
        {
            delayMs = value < 0 ? 0 : value;
        }

        private static ModuleVrc3 GetActiveModule(GestureManagerComponent manager)
        {
            if (manager && manager.Module is ModuleVrc3 module && module.Active && !module.IsInvalid() && module.Avatar)
            {
                return module;
            }
            return null;
        }

        public static bool CheckIfValidSource(GestureManagerComponent manager)
        {
            return GetActiveModule(manager) != null;
        }

        private static VRCExpressionParameters.Parameter[] GetExpressions()
        {
            var local = GetActiveModule(source);
            var list = local?.AvatarDescriptor?.expressionParameters?.parameters;
            return list ?? new VRCExpressionParameters.Parameter[0];
        }

        private static bool CheckIfSyncedParam(VRCExpressionParameters.Parameter param)
        {
            return param != null && param.networkSynced && !string.IsNullOrEmpty(param.name) && param.name != "IsLocal";
        }

        public static List<ParamData> GetParameters()
        {
            var result = new List<ParamData>();
            var seen = new HashSet<string>();
            var paramsList = GetExpressions();

            for (int i = 0; i < paramsList.Length; i++)
            {
                var p = paramsList[i];
                if (p == null || string.IsNullOrEmpty(p.name) || !seen.Add(p.name)) continue;

                result.Add(new ParamData
                {
                    Name = p.name,
                    IsSynced = CheckIfSyncedParam(p)
                });
            }

            return result;
        }

        private static ModuleVrc3 FindModule(GameObject avi)
        {
            if (!avi) return null;

            var local = GetActiveModule(source);
            if (local != null && avi == local.Avatar) return local;

            for (int i = 0; i < remotes.Count; i++)
            {
                if (remotes[i].Avatar == avi) return remotes[i].Module;
            }

            return null;
        }

        public static float GetParamValue(GameObject avi, string paramName)
        {
            var module = FindModule(avi);
            if (module == null) return float.NaN;

            var param = module.GetParam(paramName);
            return param != null ? param.FloatValue() : float.NaN;
        }

        public static List<string> GetRoles(GameObject avi)
        {
            var module = FindModule(avi);
            if (module == null) return new List<string>();
            return GestureManagerBindings.GetRoles(module);
        }

        public static LiveLayer? GetLayer(GameObject avi, string role)
        {
            var module = FindModule(avi);
            if (module == null) return null;
            return GestureManagerBindings.GetLayer(module, role);
        }

        public static GameObject SpawnClone()
        {
            CheckSource();

            if (!EditorApplication.isPlaying || boundSource == null)
            {
                Debug.LogWarning("Cannot spawn clone; no active source avatar");
                return null;
            }

            var local = boundSource;
            var backupAvi = GestureManagerBindings.GetBackupAvatar(local);
            var clone = new RemoteClone();

            try
            {
                int slot = 1;
                while (remotes.Any(r => r.Slot == slot)) slot++;
                clone.Slot = slot;

                var origin = local.Avatar.transform;
                var descriptor = UnityObject.Instantiate(backupAvi);
                var aviObject = descriptor.gameObject;
                clone.Avatar = aviObject;

                nextCloneId++;
                aviObject.name = $"{local.Avatar.name} (Network {nextCloneId})";
                aviObject.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

                if (aviObject.scene != local.Avatar.scene)
                {
                    SceneManager.MoveGameObjectToScene(aviObject, local.Avatar.scene);
                }

                var spawnPos = origin.position + origin.right * (SPAWN_OFFSET * clone.Slot);
                aviObject.transform.SetPositionAndRotation(spawnPos, origin.rotation);
                aviObject.transform.localScale = origin.lossyScale;

                var rootAnimator = aviObject.GetComponent<Animator>();
                if (rootAnimator) rootAnimator.runtimeAnimatorController = null;
                aviObject.SetActive(true);

                clone.Module = new ModuleVrc3(descriptor);
                clone.Module.Connect(new ModuleSettings
                {
                    isRemote = true,
                    vrMode = local.Settings.vrMode
                });
                clone.Connected = true;

                CheckParamChanges(clone, EditorApplication.timeSinceStartup);

                remotes.Add(clone);
                cloneAvatars.Add(aviObject);
                return aviObject;
            }
            catch (Exception e)
            {
                Debug.LogError($"Error spawning network clone: {e.Message}");
                CleanupClone(clone);
                throw;
            }
        }

        public static void RemoveClone(GameObject avi)
        {
            for (int i = 0; i < remotes.Count; i++)
            {
                if (remotes[i].Avatar == avi)
                {
                    RemoveAt(i);
                    return;
                }
            }
        }

        private static void RemoveAt(int idx)
        {
            var clone = remotes[idx];
            remotes.RemoveAt(idx);
            cloneAvatars.RemoveAt(idx);
            CleanupClone(clone);
        }

        private static void CleanClones()
        {
            for (int i = remotes.Count - 1; i >= 0; i--)
            {
                RemoveAt(i);
            }
        }

        private static void CleanupClone(RemoteClone clone)
        {
            clone.PendingChanges.Clear();

            var module = clone.Module;
            bool incomplete = module != null && (!clone.Connected || module.IsInvalid());
            var graph = incomplete ? GestureManagerBindings.GetPlayableGraph(module) : default;

            if (incomplete && clone.Avatar)
            {
                UnityObject.DestroyImmediate(clone.Avatar);
            }

            if (module != null && module.Active)
            {
                try
                {
                    module.Disconnect();
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"Error disconnecting network clone: {e.Message}");
                }
            }

            if (graph.IsValid()) graph.Destroy();
            if (clone.Avatar) UnityObject.DestroyImmediate(clone.Avatar);
        }

        private static void CheckSource()
        {
            var current = GetActiveModule(source);
            if (current == boundSource) return;

            CleanClones();
            boundSource = current;
        }

        public static void Stop()
        {
            CleanClones();
            boundSource = null;
            source = null;
            nextCloneId = 0;
        }

        public static void Update()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused) return;

            CheckSource();
            if (remotes.Count == 0) return;

            double now = EditorApplication.timeSinceStartup;

            for (int i = remotes.Count - 1; i >= 0; i--)
            {
                var clone = remotes[i];
                if (clone.Module.IsInvalid())
                {
                    RemoveAt(i);
                    continue;
                }

                CheckParamChanges(clone, now);
                ApplyPendingParams(clone, now);

                clone.Module.Update();
                clone.Module.LateUpdate();
            }
        }

        private static void CheckParamChanges(RemoteClone clone, double now)
        {
            double delaySeconds = delayMs / 1000.0;

            foreach(var param in boundSource.Params.Values)
            {
                if (param == null || string.IsNullOrEmpty(param.Name)) continue;
                if(param.Sync == Vrc3DefaultParams.SyncType.No || param.Name == "IsLocal") continue;

                float value = param.SyncValue();
                if (clone.LastSeenValues.TryGetValue(param.Name, out float prev) && prev == value)
                {
                    continue;
                }

                clone.LastSeenValues[param.Name] = value;

                if (delaySeconds <= 0)
                {
                    clone.PendingChanges.RemoveAll(q => q.Name == param.Name);
                    var remoteParam = clone.Module.GetParam(param.Name);
                    if(remoteParam != null) remoteParam.Set(clone.Module, value);
                }
                else
                {
                    double due = now + delaySeconds;
                    clone.PendingChanges.RemoveAll(q => q.Name == param.Name && q.DueTime >= due);
                    clone.PendingChanges.Add(new QueuedParam
                    {
                        Name = param.Name,
                        Value = value,
                        DueTime = due
                    });
                }
            }
        }

        private static void ApplyPendingParams(RemoteClone clone, double now)
        {
            for (int i = 0; i < clone.PendingChanges.Count; i++)
            {
                var item = clone.PendingChanges[i];
                if (item.DueTime > now) continue;

                var param = clone.Module.GetParam(item.Name);
                if (param != null) param.Set(clone.Module, item.Value);

                clone.PendingChanges.RemoveAt(i);
                i--;
            }
        }
    }
}
