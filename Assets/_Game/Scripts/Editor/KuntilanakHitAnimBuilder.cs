using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Pucaci.Editor
{
    public static class KuntilanakHitAnimBuilder
    {
        [MenuItem("Tools/Pucaci/Build Kuntilanak Hit & Death Animations")]
        public static string Build()
        {
            var idleClip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/_Game/Models/Hantu/Kuntilanak/Kuntilanak_Idle.anim");
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>("Assets/_Game/Models/Hantu/Kuntilanak/Kuntilanak.controller");
            if (idleClip == null || ctrl == null)
            {
                return "MISSING_ASSET";
            }

            var bindings = AnimationUtility.GetCurveBindings(idleClip);
            var basePos = new Dictionary<string, Vector3>();
            var baseRot = new Dictionary<string, Quaternion>();

            foreach (var b in bindings)
            {
                var curve = AnimationUtility.GetEditorCurve(idleClip, b);
                if (curve == null) continue;
                float v0 = curve.Evaluate(0f);

                if (b.propertyName.StartsWith("m_LocalPosition."))
                {
                    if (!basePos.ContainsKey(b.path)) basePos[b.path] = Vector3.zero;
                    var v = basePos[b.path];
                    if (b.propertyName.EndsWith(".x")) v.x = v0;
                    else if (b.propertyName.EndsWith(".y")) v.y = v0;
                    else if (b.propertyName.EndsWith(".z")) v.z = v0;
                    basePos[b.path] = v;
                }
                else if (b.propertyName.StartsWith("m_LocalRotation."))
                {
                    if (!baseRot.ContainsKey(b.path)) baseRot[b.path] = Quaternion.identity;
                    var q = baseRot[b.path];
                    if (b.propertyName.EndsWith(".x")) q.x = v0;
                    else if (b.propertyName.EndsWith(".y")) q.y = v0;
                    else if (b.propertyName.EndsWith(".z")) q.z = v0;
                    else if (b.propertyName.EndsWith(".w")) q.w = v0;
                    baseRot[b.path] = q;
                }
            }

            string rootBone = "Armature.001/Bone";
            string spine1 = "Armature.001/Bone/Bone.001";
            string chest = "Armature.001/Bone/Bone.001/Bone.002/Bone.003";
            string head = "Armature.001/Bone/Bone.001/Bone.002/Bone.003/Bone.004/Bone.005";
            string armL = "Armature.001/Bone/Bone.001/Bone.002/Bone.003/Bone.006.L";
            string armR = "Armature.001/Bone/Bone.001/Bone.002/Bone.003/Bone.006.R";

            // 1. Kuntilanak_Hit.anim
            string hitPath = "Assets/_Game/Models/Hantu/Kuntilanak/Kuntilanak_Hit.anim";
            var hitClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(hitPath);
            if (hitClip == null)
            {
                hitClip = new AnimationClip();
                AssetDatabase.CreateAsset(hitClip, hitPath);
            }
            hitClip.ClearCurves();

            float[] ht = { 0f, 0.09f, 0.22f, 0.44f };
            AddPosKeys(hitClip, basePos, rootBone, ht, new[]
            {
                Vector3.zero,
                new Vector3(0f, -0.06f, -0.14f),
                new Vector3(0f, -0.04f, -0.10f),
                Vector3.zero
            });
            AddRotKeys(hitClip, baseRot, spine1, ht, new[]
            {
                Quaternion.identity,
                Quaternion.Euler(-22f, 8f, 0f),
                Quaternion.Euler(-14f, -6f, 0f),
                Quaternion.identity
            });
            AddRotKeys(hitClip, baseRot, chest, ht, new[]
            {
                Quaternion.identity,
                Quaternion.Euler(-18f, 10f, -6f),
                Quaternion.Euler(-10f, -8f, 4f),
                Quaternion.identity
            });
            AddRotKeys(hitClip, baseRot, head, ht, new[]
            {
                Quaternion.identity,
                Quaternion.Euler(-26f, -14f, 8f),
                Quaternion.Euler(-16f, 12f, -6f),
                Quaternion.identity
            });
            AddRotKeys(hitClip, baseRot, armL, ht, new[]
            {
                Quaternion.identity,
                Quaternion.Euler(-18f, 0f, -35f),
                Quaternion.Euler(-10f, 0f, -20f),
                Quaternion.identity
            });
            AddRotKeys(hitClip, baseRot, armR, ht, new[]
            {
                Quaternion.identity,
                Quaternion.Euler(-18f, 0f, 35f),
                Quaternion.Euler(-10f, 0f, 20f),
                Quaternion.identity
            });
            hitClip.EnsureQuaternionContinuity();
            EditorUtility.SetDirty(hitClip);

            // 2. Kuntilanak_Death.anim
            string deathPath = "Assets/_Game/Models/Hantu/Kuntilanak/Kuntilanak_Death.anim";
            var deathClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(deathPath);
            if (deathClip == null)
            {
                deathClip = new AnimationClip();
                AssetDatabase.CreateAsset(deathClip, deathPath);
            }
            deathClip.ClearCurves();

            float[] dt = { 0f, 0.25f, 0.60f, 0.85f };
            AddPosKeys(deathClip, basePos, rootBone, dt, new[]
            {
                Vector3.zero,
                new Vector3(0f, -0.25f, -0.15f),
                new Vector3(0f, -0.68f, -0.35f),
                new Vector3(0f, -0.78f, -0.40f)
            });
            AddRotKeys(deathClip, baseRot, rootBone, dt, new[]
            {
                Quaternion.identity,
                Quaternion.Euler(-25f, 5f, 8f),
                Quaternion.Euler(-65f, 10f, 14f),
                Quaternion.Euler(-82f, 12f, 18f)
            });
            AddRotKeys(deathClip, baseRot, head, dt, new[]
            {
                Quaternion.identity,
                Quaternion.Euler(-20f, -10f, 0f),
                Quaternion.Euler(15f, -15f, 12f),
                Quaternion.Euler(25f, -18f, 15f)
            });
            AddRotKeys(deathClip, baseRot, armL, dt, new[]
            {
                Quaternion.identity,
                Quaternion.Euler(-20f, 0f, -35f),
                Quaternion.Euler(15f, 0f, -55f),
                Quaternion.Euler(25f, 0f, -65f)
            });
            AddRotKeys(deathClip, baseRot, armR, dt, new[]
            {
                Quaternion.identity,
                Quaternion.Euler(-20f, 0f, 35f),
                Quaternion.Euler(15f, 0f, 55f),
                Quaternion.Euler(25f, 0f, 65f)
            });
            deathClip.EnsureQuaternionContinuity();
            EditorUtility.SetDirty(deathClip);

            // 3. Wire into Kuntilanak.controller
            EnsureTrigger(ctrl, "Hit");
            EnsureTrigger(ctrl, "Death");
            EnsureTrigger(ctrl, "Die");
            EnsureTrigger(ctrl, "GetUp");

            var sm = ctrl.layers[0].stateMachine;
            var idleState = FindOrAddState(sm, "Idle");
            var hitState = FindOrAddState(sm, "Hit");
            hitState.motion = hitClip;
            hitState.writeDefaultValues = true;

            var deathState = FindOrAddState(sm, "Death");
            deathState.motion = deathClip;
            deathState.writeDefaultValues = true;

            var anyList = new List<AnimatorStateTransition>(sm.anyStateTransitions);
            foreach (var tr in anyList)
            {
                if (tr.destinationState == hitState || tr.destinationState == deathState)
                {
                    sm.RemoveAnyStateTransition(tr);
                }
            }

            var toHit = sm.AddAnyStateTransition(hitState);
            toHit.AddCondition(AnimatorConditionMode.If, 0, "Hit");
            toHit.duration = 0.06f;
            toHit.hasExitTime = false;
            toHit.canTransitionToSelf = true;

            foreach (var tr in new List<AnimatorStateTransition>(hitState.transitions))
            {
                hitState.RemoveTransition(tr);
            }
            var hitToIdle = hitState.AddTransition(idleState);
            hitToIdle.hasExitTime = true;
            hitToIdle.exitTime = 0.9f;
            hitToIdle.duration = 0.14f;

            var toDeath1 = sm.AddAnyStateTransition(deathState);
            toDeath1.AddCondition(AnimatorConditionMode.If, 0, "Death");
            toDeath1.duration = 0.08f;
            toDeath1.hasExitTime = false;
            toDeath1.canTransitionToSelf = false;

            var toDeath2 = sm.AddAnyStateTransition(deathState);
            toDeath2.AddCondition(AnimatorConditionMode.If, 0, "Die");
            toDeath2.duration = 0.08f;
            toDeath2.hasExitTime = false;
            toDeath2.canTransitionToSelf = false;

            foreach (var tr in new List<AnimatorStateTransition>(deathState.transitions))
            {
                deathState.RemoveTransition(tr);
            }
            var deathToIdle = deathState.AddTransition(idleState);
            deathToIdle.AddCondition(AnimatorConditionMode.If, 0, "GetUp");
            deathToIdle.hasExitTime = false;
            deathToIdle.duration = 0.2f;

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            Debug.Log("[KuntilanakHitAnimBuilder] Kuntilanak_Hit.anim, Kuntilanak_Death.anim, and Kuntilanak.controller updated.");
            return "WIRED_KUNTILANAK_HIT_AND_DEATH_OK";
        }

        private static void EnsureTrigger(AnimatorController ctrl, string paramName)
        {
            foreach (var p in ctrl.parameters)
            {
                if (p.name == paramName) return;
            }
            ctrl.AddParameter(paramName, AnimatorControllerParameterType.Trigger);
        }

        private static AnimatorState FindOrAddState(AnimatorStateMachine sm, string stateName)
        {
            foreach (var cs in sm.states)
            {
                if (cs.state.name == stateName) return cs.state;
            }
            return sm.AddState(stateName);
        }

        private static void AddRotKeys(AnimationClip clip, Dictionary<string, Quaternion> baseRot, string path, float[] times, Quaternion[] deltas)
        {
            Quaternion q0 = baseRot.ContainsKey(path) ? Quaternion.Normalize(baseRot[path]) : Quaternion.identity;
            var kx = new Keyframe[times.Length];
            var ky = new Keyframe[times.Length];
            var kz = new Keyframe[times.Length];
            var kw = new Keyframe[times.Length];
            for (int i = 0; i < times.Length; i++)
            {
                var q = Quaternion.Normalize(q0 * deltas[i]);
                kx[i] = new Keyframe(times[i], q.x);
                ky[i] = new Keyframe(times[i], q.y);
                kz[i] = new Keyframe(times[i], q.z);
                kw[i] = new Keyframe(times[i], q.w);
            }
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.x", new AnimationCurve(kx));
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.y", new AnimationCurve(ky));
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.z", new AnimationCurve(kz));
            clip.SetCurve(path, typeof(Transform), "m_LocalRotation.w", new AnimationCurve(kw));
        }

        private static void AddPosKeys(AnimationClip clip, Dictionary<string, Vector3> basePos, string path, float[] times, Vector3[] deltas)
        {
            Vector3 p0 = basePos.ContainsKey(path) ? basePos[path] : Vector3.zero;
            var kx = new Keyframe[times.Length];
            var ky = new Keyframe[times.Length];
            var kz = new Keyframe[times.Length];
            for (int i = 0; i < times.Length; i++)
            {
                var p = p0 + deltas[i];
                kx[i] = new Keyframe(times[i], p.x);
                ky[i] = new Keyframe(times[i], p.y);
                kz[i] = new Keyframe(times[i], p.z);
            }
            clip.SetCurve(path, typeof(Transform), "m_LocalPosition.x", new AnimationCurve(kx));
            clip.SetCurve(path, typeof(Transform), "m_LocalPosition.y", new AnimationCurve(ky));
            clip.SetCurve(path, typeof(Transform), "m_LocalPosition.z", new AnimationCurve(kz));
        }
    }
}
