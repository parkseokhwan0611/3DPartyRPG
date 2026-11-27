using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

// AnimeDarkElf 체형 비율 굽기 — 원본 프리팹·FBX는 그대로 두고, 비율을 바꾼 메시·아바타·프리팹을 새로 만든다.
//  · 머리 0.9배 (머리 아래 뼈·머리카락·귀·눈 전부 함께)
//  · 허벅지·종아리를 뼈 방향으로 1.04배 (다리 길이 +4%, 굵기는 그대로)
//  · 쇄골을 뼈 방향으로 1.15배 (어깨 폭 +15%)
// 뼈에 스케일을 남기지 않고 "새 기본 자세(바인드 포즈)"로 구워서, 휴머노이드 리타깃·발 위치·팔 회전이 정상으로 동작한다.
// 표정 셰이프키(블렌드셰이프)도 같은 변형을 적용해 유지한다.
public static class AnimeDarkElfProportionBaker
{
    const string SrcPrefab  = "Assets/AnimeDarkElf/Prefab/AnimeDarkElf.prefab";
    const string OutDir     = "Assets/AnimeDarkElf/Proportioned";
    const string OutPrefab  = OutDir + "/AnimeDarkElf_Proportioned.prefab";
    const string ScenePath  = "Assets/AnimeDarkElf/AnimeDarkElf.unity";
    const string CompareObj = "AnimeDarkElf HeadScale";
    const string NewObjName = "AnimeDarkElf Proportioned";

    const float HeadScale       = 0.90f;
    const float LegStretch      = 1.04f;
    const float ShoulderStretch = 1.15f;

    // 뼈 이름 → (방향을 정할 자식 뼈, 늘릴 배율)
    static readonly Dictionary<string, (string child, float k)> Stretch = new Dictionary<string, (string, float)>
    {
        { "thigh_l",    ("calf_l",     LegStretch) },
        { "thigh_r",    ("calf_r",     LegStretch) },
        { "calf_l",     ("foot_l",     LegStretch) },
        { "calf_r",     ("foot_r",     LegStretch) },
        { "clavicle_l", ("upperarm_l", ShoulderStretch) },
        { "clavicle_r", ("upperarm_r", ShoulderStretch) },
    };

    [MenuItem("Tools/AnimeDarkElf/Bake Proportions (Head 0.9, Legs +4%, Shoulders +15%)")]
    public static void BakeMenu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Run(null);
    }

    // 배치 모드: Unity.exe -batchmode -executeMethod AnimeDarkElfProportionBaker.BakeBatch [-previewOut 경로.png] -quit
    public static void BakeBatch()
    {
        string preview = null;
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "-previewOut") preview = args[i + 1];
        Run(preview);
    }

    // 배치 모드 미리보기만: HeadScale과 Proportioned를 나란히 정면·측면 촬영
    public static void PreviewBatch()
    {
        string path = null;
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-previewOut") path = args[i + 1];
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        GameObject a = null, b = null;
        foreach (var go in scene.GetRootGameObjects()) { if (go.name == CompareObj) a = go; if (go.name == NewObjName) b = go; }
        if (a == null || b == null) { Debug.LogError("[ProportionBaker] 비교 대상 없음"); return; }
        Vector3 mid = (a.transform.position + b.transform.position) * 0.5f + Vector3.up * 0.85f;
        Shot(mid, Vector3.forward, path.Replace(".png", "_front.png"));
        // 측면: 두 모델이 x축으로 나란하므로 앞뒤로 살짝 벌려 겹치지 않게 찍는다
        Vector3 pa = a.transform.position, pb = b.transform.position;
        a.transform.position = new Vector3(mid.x, pa.y, pa.z - 0.5f);
        b.transform.position = new Vector3(mid.x, pb.y, pb.z + 0.5f);
        Shot(new Vector3(mid.x, mid.y, (pa.z + pb.z) * 0.5f), Vector3.left, path.Replace(".png", "_side.png"));
    }

    public static void PreviewHeadsBatch()
    {
        string path = null;
        var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-previewOut") path = args[i + 1];
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        foreach (var go in scene.GetRootGameObjects())
        {
            if (go.name != CompareObj && go.name != NewObjName) continue;
            Transform head = FindDeep(go.transform, "head");
            Shot(head.position + Vector3.up * 0.09f, Vector3.forward, path.Replace(".png", "_" + (go.name == NewObjName ? "new" : "old") + ".png"), 0.16f);
        }
    }

    static void Shot(Vector3 center, Vector3 fromDir, string path, float size = 1.0f)
    {
        var camGo = new GameObject("PreviewCam");
        var cam = camGo.AddComponent<Camera>();
        cam.orthographic = true; cam.orthographicSize = size;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.white;
        cam.transform.position = center + fromDir * 5f;
        cam.transform.LookAt(center);
        var rt = new RenderTexture(1200, 1000, 24);
        cam.targetTexture = rt; cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1200, 1000, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1200, 1000), 0, 0); tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        RenderTexture.active = null; cam.targetTexture = null;
        Object.DestroyImmediate(camGo); Object.DestroyImmediate(rt); Object.DestroyImmediate(tex);
    }

    static void Run(string previewPath)
    {
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(SrcPrefab);
        if (src == null) { Debug.LogError("[ProportionBaker] 원본 프리팹 없음: " + SrcPrefab); return; }
        if (!AssetDatabase.IsValidFolder(OutDir)) AssetDatabase.CreateFolder("Assets/AnimeDarkElf", "Proportioned");

        var root = (GameObject)PrefabUtility.InstantiatePrefab(src);
        PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        root.name = "AnimeDarkElf_Proportioned";

        var smrs = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        var orig = new Dictionary<SkinnedMeshRenderer, Mesh>();
        foreach (var r in smrs) orig[r] = r.sharedMesh;
        LogBindError(smrs);

        // 1) 새 기본 자세: 늘린 뼈의 자식 위치를 밀어낸다 (회전·스케일은 그대로)
        var S = new Dictionary<Transform, Matrix4x4>();
        Transform hips = FindDeep(root.transform, "pelvis");
        Transform dbgCalf = FindDeep(root.transform, "calf_l"), dbgEye = FindDeep(root.transform, "Eye_l");
        Debug.Log($"[ProportionBaker] 적용 전 calf_l {dbgCalf.localPosition:F5} Eye_l {dbgEye.localPosition:F5}");
        ApplyRest(root.transform, Matrix4x4.identity, false, S);
        Debug.Log($"[ProportionBaker] 적용 후 calf_l {dbgCalf.localPosition:F5} Eye_l {dbgEye.localPosition:F5}");

        // 2) 한 번 구워서 발이 땅에 닿도록 골반을 올릴 높이를 구한다
        float origMin = MinY(smrs, orig, null, null);
        var baked = BakeAll(smrs, orig, S);
        float newMin = MinY(smrs, orig, baked, S);
        float lift = origMin - newMin;
        if (hips != null && Mathf.Abs(lift) > 1e-5f)
        {
            hips.localPosition += hips.parent.InverseTransformVector(Vector3.up * lift);
            baked = BakeAll(smrs, orig, S);
        }
        Debug.Log($"[ProportionBaker] 발 높이 보정 {lift * 100f:F1}cm (원래 최저점 {origMin:F4}, 보정 전 {newMin:F4})");

        // 새 기본 자세 스냅샷 — 이후 단계에서 휴머노이드 뼈가 원래 자세로 되돌아가는지 감시·복구
        var snap = new Dictionary<Transform, (Vector3 p, Quaternion r, Vector3 s)>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) snap[t] = (t.localPosition, t.localRotation, t.localScale);
        CheckSnap("굽기 직후", snap, false);

        // 3) 메시 저장 + 바인드 포즈 갱신
        foreach (var r in smrs)
        {
            if (!baked.TryGetValue(r, out var mesh)) continue;
            var bp = new Matrix4x4[r.bones.Length];
            for (int i = 0; i < bp.Length; i++)
                bp[i] = r.bones[i] != null ? r.bones[i].worldToLocalMatrix * r.transform.localToWorldMatrix : Matrix4x4.identity;
            mesh.bindposes = bp;
            mesh.RecalculateBounds();
            string path = $"{OutDir}/{Safe(r.name)}_Proportioned.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            r.sharedMesh = mesh;
        }

        // 4) 새 뼈대로 휴머노이드 아바타 다시 만들기 (본 매핑은 원본 그대로)
        var animator = root.GetComponent<Animator>();
        if (animator != null && animator.avatar != null && animator.avatar.isHuman)
        {
            HumanDescription hd = animator.avatar.humanDescription;
            // 아바타의 기준 자세는 원본 아바타의 T포즈 회전을 그대로 쓰고, 위치(뼈 길이)만 새 값으로 바꾼다.
            // 모델의 현재 자세(A포즈 팔)를 기준으로 삼으면 리타깃된 팔 각도가 통째로 어긋난다.
            var origSkel = new Dictionary<string, SkeletonBone>();
            foreach (var sb in hd.skeleton) origSkel[sb.name] = sb;
            var skel = new List<SkeletonBone>();
            int kept = 0;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var nb = new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale };
                if (t != root.transform && origSkel.TryGetValue(t.name, out var ob)) { nb.rotation = ob.rotation; nb.scale = ob.scale; kept++; }
                skel.Add(nb);
            }
            if (origSkel.TryGetValue("upperarm_l", out var oua))
            {
                var cur = FindDeep(root.transform, "upperarm_l");
                Debug.Log($"[ProportionBaker] upperarm_l 아바타 기준 회전과 모델 자세 차이 {Quaternion.Angle(oua.rotation, cur.localRotation):F1}도");
            }
            Debug.Log($"[ProportionBaker] 원본 아바타 기준 회전 유지 {kept}개");
            hd.skeleton = skel.ToArray();
            Avatar av = AvatarBuilder.BuildHumanAvatar(root, hd);
            av.name = "AnimeDarkElf_ProportionedAvatar";
            Debug.Log($"[ProportionBaker] 아바타 valid={av.isValid} human={av.isHuman}");
            foreach (var sb in av.humanDescription.skeleton)
                if (sb.name == "pelvis" || sb.name == "calf_l" || sb.name == "Eye_l" || sb.name == "upperarm_l")
                    Debug.Log($"[ProportionBaker] 아바타 뼈대 {sb.name} {sb.position:F5}");
            Debug.Log($"[ProportionBaker] 아바타 뼈대 수 {av.humanDescription.skeleton.Length}, 루트 {av.humanDescription.skeleton[0].name} (오브젝트 {root.name})");
            string avPath = OutDir + "/AnimeDarkElf_ProportionedAvatar.asset";
            AssetDatabase.DeleteAsset(avPath);
            AssetDatabase.CreateAsset(av, avPath);
            animator.avatar = av;
        }

        CheckSnap("아바타 지정 후", snap, true);

        // 5) 프리팹 저장
        var prefab = PrefabUtility.SaveAsPrefabAsset(root, OutPrefab);
        {
            var saved = new Dictionary<string, Vector3>();
            foreach (var t in prefab.GetComponentsInChildren<Transform>(true)) saved[t.name] = t.localPosition;
            int bad = 0;
            foreach (var kv in snap) if (saved.TryGetValue(kv.Key.name, out var sp) && (sp - kv.Value.p).sqrMagnitude > 1e-10f) { if (bad < 5) Debug.Log($"[ProportionBaker] 저장 후 위치 다름: {kv.Key.name} {kv.Value.p:F5} → {sp:F5}"); bad++; }
            Debug.Log($"[ProportionBaker] 저장된 프리팹 위치 불일치 {bad}개");
        }
        Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        Debug.Log("[ProportionBaker] 프리팹 저장: " + OutPrefab);

        // 6) 씬에 비교용으로 배치 (HeadScale 왼쪽)
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        // 이미 배치된 오브젝트가 있으면 위치·컨트롤러를 이어받아 교체 (비교용 HeadScale을 지운 뒤에도 그 자리 유지)
        bool hadOld = false; Vector3 oldPos = Vector3.zero; Quaternion oldRot = Quaternion.identity; RuntimeAnimatorController oldCtrl = null;
        foreach (var go in scene.GetRootGameObjects())
            if (go.name == NewObjName)
            {
                hadOld = true; oldPos = go.transform.position; oldRot = go.transform.rotation;
                var oa = go.GetComponent<Animator>(); if (oa != null) oldCtrl = oa.runtimeAnimatorController;
                Object.DestroyImmediate(go);
            }
        GameObject cmp = null;
        foreach (var go in scene.GetRootGameObjects()) if (go.name == CompareObj) cmp = go;
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        inst.name = NewObjName;
        if (hadOld)
        {
            inst.transform.SetPositionAndRotation(oldPos, oldRot);
            var a1 = inst.GetComponent<Animator>();
            if (a1 != null && oldCtrl != null) a1.runtimeAnimatorController = oldCtrl;
        }
        else if (cmp != null)
        {
            inst.transform.SetPositionAndRotation(cmp.transform.position + new Vector3(-1.2f, 0f, 0f), cmp.transform.rotation);
            var a0 = cmp.GetComponent<Animator>(); var a1 = inst.GetComponent<Animator>();
            if (a0 != null && a1 != null)
            {
                a1.runtimeAnimatorController = a0.runtimeAnimatorController;
                a1.applyRootMotion = a0.applyRootMotion;
                a1.updateMode      = a0.updateMode;
                a1.cullingMode     = a0.cullingMode;
            }
        }
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[ProportionBaker] 씬에 배치: " + NewObjName);

        if (!string.IsNullOrEmpty(previewPath)) RenderPreview(scene, cmp, previewPath);
    }

    // 자식 위치를 부모의 늘림 배율만큼 밀어내고, 각 뼈의 "자기 변형" 행렬을 기록한다
    static void ApplyRest(Transform t, Matrix4x4 parentC, bool underHead, Dictionary<Transform, Matrix4x4> S)
    {
        t.localPosition = parentC.MultiplyVector(t.localPosition);

        Matrix4x4 s = Matrix4x4.identity;
        bool isHead = t.name == "head";
        if (Stretch.TryGetValue(t.name, out var def))
        {
            Transform c = t.Find(def.child);
            if (c != null)
            {
                Vector3 p = c.localPosition; // 아직 수정 전 (자식은 아래에서 처리)
                int axis = Mathf.Abs(p.x) >= Mathf.Abs(p.y) && Mathf.Abs(p.x) >= Mathf.Abs(p.z) ? 0 : (Mathf.Abs(p.y) >= Mathf.Abs(p.z) ? 1 : 2);
                Vector3 k = Vector3.one; k[axis] = def.k;
                s = Matrix4x4.Scale(k);
            }
        }
        else if (isHead || underHead) s = Matrix4x4.Scale(Vector3.one * HeadScale);
        else if (t.name.Contains("twist") && t.parent != null && S.TryGetValue(t.parent, out var ps)) s = ps;

        S[t] = s;
        foreach (Transform c in t) ApplyRest(c, s, underHead || isHead, S);
    }

    static Dictionary<SkinnedMeshRenderer, Mesh> BakeAll(SkinnedMeshRenderer[] smrs, Dictionary<SkinnedMeshRenderer, Mesh> orig, Dictionary<Transform, Matrix4x4> S)
    {
        var result = new Dictionary<SkinnedMeshRenderer, Mesh>();
        foreach (var r in smrs)
        {
            Mesh src = orig[r];
            if (src == null) continue;
            var M = SkinMatrices(r, src, S);
            Matrix4x4 w2l = r.transform.worldToLocalMatrix;

            var m = Object.Instantiate(src);
            m.name = src.name + "_Proportioned";
            var vb  = src.vertices; var nb = src.normals; var tb = src.tangents;
            var bpv = src.GetBonesPerVertex(); var bw = src.GetAllBoneWeights();
            var v2 = new Vector3[vb.Length]; var n2 = new Vector3[nb.Length]; var t2 = new Vector4[tb.Length];
            var vm = new Matrix4x4[vb.Length];
            int wi = 0;
            for (int i = 0; i < vb.Length; i++)
            {
                Matrix4x4 acc = Zero();
                int cnt = bpv.Length > 0 ? bpv[i] : 0;
                float sum = 0f;
                for (int j = 0; j < cnt; j++, wi++) { var w = bw[wi]; acc = Add(acc, M[w.boneIndex], w.weight); sum += w.weight; }
                if (sum <= 0f) acc = r.transform.localToWorldMatrix; // 가중치 없는 정점은 그대로
                Matrix4x4 local = w2l * acc;
                vm[i] = local;
                v2[i] = local.MultiplyPoint3x4(vb[i]);
                if (i < nb.Length) n2[i] = local.inverse.transpose.MultiplyVector(nb[i]).normalized;
                if (i < tb.Length) { Vector3 tt = local.MultiplyVector(tb[i]).normalized; t2[i] = new Vector4(tt.x, tt.y, tt.z, tb[i].w); }
            }
            m.vertices = v2;
            if (nb.Length > 0) m.normals = n2;
            if (tb.Length > 0) m.tangents = t2;

            // 블렌드셰이프: 정점 이동량에도 같은 변형(선형 부분)을 적용
            int shapes = src.blendShapeCount;
            if (shapes > 0)
            {
                var names = new string[shapes]; var frames = new List<(float w, Vector3[] dv, Vector3[] dn, Vector3[] dt)>[shapes];
                for (int s = 0; s < shapes; s++)
                {
                    names[s] = src.GetBlendShapeName(s);
                    frames[s] = new List<(float, Vector3[], Vector3[], Vector3[])>();
                    for (int f = 0; f < src.GetBlendShapeFrameCount(s); f++)
                    {
                        var dv = new Vector3[vb.Length]; var dn = new Vector3[vb.Length]; var dt = new Vector3[vb.Length];
                        src.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                        for (int i = 0; i < vb.Length; i++)
                        {
                            dv[i] = vm[i].MultiplyVector(dv[i]);
                            dn[i] = vm[i].MultiplyVector(dn[i]);
                            dt[i] = vm[i].MultiplyVector(dt[i]);
                        }
                        frames[s].Add((src.GetBlendShapeFrameWeight(s, f), dv, dn, dt));
                    }
                }
                m.ClearBlendShapes();
                for (int s = 0; s < shapes; s++)
                    foreach (var fr in frames[s]) m.AddBlendShapeFrame(names[s], fr.w, fr.dv, fr.dn, fr.dt);
            }
            result[r] = m;
        }
        return result;
    }

    // 뼈 i의 스키닝 행렬 = (새 자세의 뼈 행렬 × 자기 늘림) × 원래 바인드 포즈 → 월드 좌표
    static Matrix4x4[] SkinMatrices(SkinnedMeshRenderer r, Mesh src, Dictionary<Transform, Matrix4x4> S)
    {
        var bones = r.bones; var bp = src.bindposes;
        var M = new Matrix4x4[bones.Length];
        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] == null || i >= bp.Length) { M[i] = r.transform.localToWorldMatrix; continue; }
            Matrix4x4 s = S.TryGetValue(bones[i], out var sm) ? sm : Matrix4x4.identity;
            M[i] = bones[i].localToWorldMatrix * s * bp[i];
        }
        return M;
    }

    static float MinY(SkinnedMeshRenderer[] smrs, Dictionary<SkinnedMeshRenderer, Mesh> orig, Dictionary<SkinnedMeshRenderer, Mesh> baked, Dictionary<Transform, Matrix4x4> S)
    {
        float min = float.MaxValue;
        foreach (var r in smrs)
        {
            if (!r.name.StartsWith("Body")) continue;
            Mesh m = baked != null && baked.TryGetValue(r, out var b) ? b : orig[r];
            if (m == null) continue;
            foreach (var v in m.vertices) min = Mathf.Min(min, r.transform.TransformPoint(v).y);
        }
        return min == float.MaxValue ? 0f : min;
    }

    static void LogBindError(SkinnedMeshRenderer[] smrs)
    {
        float maxErr = 0f;
        foreach (var r in smrs)
        {
            var bp = r.sharedMesh != null ? r.sharedMesh.bindposes : null; if (bp == null) continue;
            for (int i = 0; i < r.bones.Length && i < bp.Length; i++)
            {
                if (r.bones[i] == null) continue;
                Matrix4x4 d = r.bones[i].localToWorldMatrix * bp[i];
                Matrix4x4 e = r.transform.localToWorldMatrix;
                for (int k = 0; k < 16; k++) maxErr = Mathf.Max(maxErr, Mathf.Abs(d[k] - e[k]));
            }
        }
        Debug.Log($"[ProportionBaker] 프리팹 자세 vs 바인드 포즈 최대 오차 {maxErr:F5} (0에 가까워야 정상)");
    }

    static void RenderPreview(UnityEngine.SceneManagement.Scene scene, GameObject cmp, string path)
    {
        Vector3 center = cmp != null ? cmp.transform.position + new Vector3(0.6f, 0.85f, 0f) : new Vector3(0, 0.85f, 0);
        var camGo = new GameObject("PreviewCam");
        var cam = camGo.AddComponent<Camera>();
        cam.orthographic = true; cam.orthographicSize = 1.05f;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.white;
        cam.transform.position = center + new Vector3(0f, 0f, 5f);
        cam.transform.LookAt(center);
        var rt = new RenderTexture(1600, 1000, 24);
        cam.targetTexture = rt; cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1600, 1000, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1600, 1000), 0, 0); tex.Apply();
        File.WriteAllBytes(path, tex.EncodeToPNG());
        RenderTexture.active = null; cam.targetTexture = null;
        Object.DestroyImmediate(camGo); Object.DestroyImmediate(rt); Object.DestroyImmediate(tex);
        Debug.Log("[ProportionBaker] 미리보기: " + path);
    }

    static void CheckSnap(string stage, Dictionary<Transform, (Vector3 p, Quaternion r, Vector3 s)> snap, bool restore)
    {
        int bad = 0;
        foreach (var kv in snap)
        {
            var t = kv.Key;
            if ((t.localPosition - kv.Value.p).sqrMagnitude > 1e-10f || Quaternion.Angle(t.localRotation, kv.Value.r) > 0.01f)
            {
                if (bad < 5) Debug.Log($"[ProportionBaker] {stage}: {t.name} 위치 {kv.Value.p:F5} → {t.localPosition:F5}");
                bad++;
                if (restore) { t.localPosition = kv.Value.p; t.localRotation = kv.Value.r; t.localScale = kv.Value.s; }
            }
        }
        Debug.Log($"[ProportionBaker] {stage}: 자세가 바뀐 뼈 {bad}개{(restore && bad > 0 ? " (복구함)" : "")}");
    }

    static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        foreach (Transform c in t) { var f = FindDeep(c, name); if (f != null) return f; }
        return null;
    }

    static Matrix4x4 Zero() { var z = new Matrix4x4(); return z; }
    static Matrix4x4 Add(Matrix4x4 a, Matrix4x4 b, float w)
    {
        for (int k = 0; k < 16; k++) a[k] += b[k] * w;
        return a;
    }
    static string Safe(string s) { foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_'); return s; }
}
