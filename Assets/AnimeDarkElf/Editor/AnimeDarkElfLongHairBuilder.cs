using System.Linq;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// VRoid에서 만든 긴 머리(Blender에서 다크엘프 머리에 맞춘 데이터)를 AnimeDarkElf_Proportioned에 붙여
// 롱헤어 프리팹을 새로 만든다. 원본·Proportioned 프리팹은 건드리지 않는다.
//  · LongHair/LongHairData.json: 정점·노멀·UV·서브메시·뼈 가중치 + VRoid 머리 흔들림 뼈 사슬(J_Sec_Hair*) + 좌표 맞춤용 기준 뼈 위치(Blender 좌표)
//  · 기준 뼈 20개로 Blender → Unity 좌표 변환을 최소제곱으로 구해 적용
//  · 기존 머리(Hair50)는 끄고 새 머리 SkinnedMeshRenderer를 추가
//  · 머리 흔들림 뼈를 head 아래에 만들고 MagicaCloth(BoneCloth)와 몸 콜라이더를 붙인다 (앞머리 사슬은 제외, head에 고정)
public static class AnimeDarkElfLongHairBuilder
{
    const string Dir        = "Assets/AnimeDarkElf/Proportioned/LongHair";
    const string DataPath   = Dir + "/LongHairData.json";
    const string SrcPrefab  = "Assets/AnimeDarkElf/Proportioned/AnimeDarkElf_Proportioned.prefab";
    const string OutPrefab  = "Assets/AnimeDarkElf/Proportioned/AnimeDarkElf_Proportioned_LongHair.prefab";
    const string BaseMat    = "Assets/AnimeDarkElf/Materials/M_Hair.mat";
    const string ScenePath  = "Assets/AnimeDarkElf/AnimeDarkElf.unity";
    const string SrcObjName = "AnimeDarkElf Proportioned";
    const string NewObjName = "AnimeDarkElf LongHair";
    const float  BangFrontY = -0.02f;   // 사슬 루트 Blender Y가 이보다 앞(작음)이면 앞머리 → 흔들림 제외

    [System.Serializable] class Sub { public string material; public string texture; public int[] triangles; }
    [System.Serializable] class Data
    {
        public float[] positions, normals, uvs, boneW, refPos, hairPos;
        public int[] boneIdx;
        public string[] boneNames, refNames, hairBones, hairParents;
        public Sub[] submeshes;
    }

    [MenuItem("Tools/AnimeDarkElf/Build Long Hair Prefab")]
    public static void Menu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Build();
    }

    public static void BuildBatch()
    {
        var av = System.Environment.GetCommandLineArgs();   // 실험용: -hairRestore <값>
        for (int i = 0; i < av.Length - 1; i++) if (av[i] == "-hairRestore") HairRestore = float.Parse(av[i + 1], System.Globalization.CultureInfo.InvariantCulture);
        for (int i = 0; i < av.Length - 1; i++) if (av[i] == "-hairDrop") HairDrop = av[i + 1];
        for (int i = 0; i < av.Length - 1; i++) if (av[i] == "-hairClav") HairClavScale = float.Parse(av[i + 1], System.Globalization.CultureInfo.InvariantCulture);
        Build();
    }

    static void Build()
    {
        var data = JsonUtility.FromJson<Data>(File.ReadAllText(DataPath));
        var src = AssetDatabase.LoadAssetAtPath<GameObject>(SrcPrefab);
        var root = (GameObject)PrefabUtility.InstantiatePrefab(src);
        PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        root.name = "AnimeDarkElf_Proportioned_LongHair";

        var map = new Dictionary<string, Transform>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (!map.ContainsKey(t.name)) map[t.name] = t;

        // 1) Blender → Unity 좌표 변환 (아핀 최소제곱)
        var A = new double[4, 4]; var B = new double[3, 4];
        for (int i = 0; i < data.refNames.Length; i++)
        {
            if (!map.TryGetValue(data.refNames[i], out var bt)) continue;
            double[] v = { data.refPos[i * 3], data.refPos[i * 3 + 1], data.refPos[i * 3 + 2], 1 };
            Vector3 q = bt.position;
            for (int r = 0; r < 4; r++)
            {
                for (int c = 0; c < 4; c++) A[r, c] += v[r] * v[c];
                B[0, r] += q.x * v[r]; B[1, r] += q.y * v[r]; B[2, r] += q.z * v[r];
            }
        }
        var Ai = Invert4(A);
        var M = Matrix4x4.identity;
        for (int k = 0; k < 3; k++)
            for (int c = 0; c < 4; c++)
            {
                double s = 0; for (int r = 0; r < 4; r++) s += B[k, r] * Ai[r, c];
                M[k, c] = (float)s;
            }
        float err = 0; int cnt = 0;
        for (int i = 0; i < data.refNames.Length; i++)
        {
            if (!map.TryGetValue(data.refNames[i], out var bt)) continue;
            var p = new Vector3(data.refPos[i * 3], data.refPos[i * 3 + 1], data.refPos[i * 3 + 2]);
            err += (M.MultiplyPoint3x4(p) - bt.position).sqrMagnitude; cnt++;
        }
        Debug.Log($"[LongHair] 좌표 맞춤 기준 뼈 {cnt}개, 평균 오차 {Mathf.Sqrt(err / Mathf.Max(cnt, 1)) * 100f:F2}cm\n{M}");
        Matrix4x4 Nm = M.inverse.transpose;

        // 2) 머리 흔들림 뼈 사슬 (VRoid J_Sec_Hair*) — head 아래에 부모 순서대로 생성
        var hairRoots = new List<Transform>();
        for (int i = 0; i < data.hairBones.Length; i++)
        {
            if (!map.TryGetValue(data.hairParents[i], out var parent)) parent = map["head"];
            var bgo = new GameObject(data.hairBones[i]);
            bgo.transform.SetParent(parent, false);
            bgo.transform.position = M.MultiplyPoint3x4(new Vector3(data.hairPos[i * 3], data.hairPos[i * 3 + 1], data.hairPos[i * 3 + 2]));
            bgo.transform.rotation = parent.rotation;
            map[bgo.name] = bgo.transform;
            if (data.hairParents[i] == "head") hairRoots.Add(bgo.transform);
        }

        // 앞머리 사슬은 흔들림에서 제외 — 사슬 루트가 이마 앞쪽(Blender -Y)에 있으면 앞머리로 보고 가중치를 head로 옮긴다
        // (옆머리·뒷머리 사슬은 루트가 귀 옆~뒤쪽이라 해당 안 됨). 가중치가 사라진 사슬은 아래에서 자동으로 지워진다
        int headIdx = System.Array.IndexOf(data.boneNames, "head");
        var isBangBone = new bool[data.boneNames.Length];
        for (int i = 0; i < data.hairBones.Length; i++)
        {
            int r = i;   // 사슬 루트까지 거슬러 올라감
            while (data.hairParents[r] != "head") r = System.Array.IndexOf(data.hairBones, data.hairParents[r]);
            if (data.hairPos[r * 3 + 1] < BangFrontY)
            {
                int bi = System.Array.IndexOf(data.boneNames, data.hairBones[i]);
                if (bi >= 0) isBangBone[bi] = true;
            }
        }

        // 3) 메시
        int n = data.positions.Length / 3;
        var verts = new Vector3[n]; var nrms = new Vector3[n]; var uvs = new Vector2[n]; var bw = new BoneWeight[n];
        var usedBone = new bool[data.boneNames.Length];
        for (int i = 0; i < n; i++)
        {
            verts[i] = M.MultiplyPoint3x4(new Vector3(data.positions[i * 3], data.positions[i * 3 + 1], data.positions[i * 3 + 2]));
            nrms[i] = Nm.MultiplyVector(new Vector3(data.normals[i * 3], data.normals[i * 3 + 1], data.normals[i * 3 + 2])).normalized;
            uvs[i] = new Vector2(data.uvs[i * 2], data.uvs[i * 2 + 1]);
            // 앞머리 사슬 가중치를 head로 합치기 (같은 뼈가 두 칸에 들어가지 않게 head 칸 하나로 모음)
            int headSlot = -1;
            for (int j = 0; j < 4; j++)
            {
                int k = i * 4 + j;
                if (data.boneIdx[k] == headIdx && headSlot < 0) { headSlot = j; continue; }
                if (!isBangBone[data.boneIdx[k]] && data.boneIdx[k] != headIdx) continue;
                if (headSlot < 0) { headSlot = j; data.boneIdx[k] = headIdx; continue; }
                data.boneW[i * 4 + headSlot] += data.boneW[k];
                data.boneW[k] = 0f; data.boneIdx[k] = headIdx;
            }
            var bwi = new BoneWeight
            {
                boneIndex0 = data.boneIdx[i * 4], weight0 = data.boneW[i * 4],
                boneIndex1 = data.boneIdx[i * 4 + 1], weight1 = data.boneW[i * 4 + 1],
                boneIndex2 = data.boneIdx[i * 4 + 2], weight2 = data.boneW[i * 4 + 2],
                boneIndex3 = data.boneIdx[i * 4 + 3], weight3 = data.boneW[i * 4 + 3],
            };
            for (int j = 0; j < 4; j++) if (data.boneW[i * 4 + j] > 0.01f) usedBone[data.boneIdx[i * 4 + j]] = true;
            bw[i] = bwi;
        }
        var bones = new Transform[data.boneNames.Length];
        for (int b = 0; b < bones.Length; b++) bones[b] = map[data.boneNames[b]];
        // 실제로 머리카락이 붙어 있는 사슬만 흔들림 대상으로 (지운 VRoid 앞머리 사슬 제외)
        var boneIndexOf = new Dictionary<Transform, int>();
        for (int b = 0; b < bones.Length; b++) boneIndexOf[bones[b]] = b;
        hairRoots.RemoveAll(rt =>
        {
            foreach (var t in rt.GetComponentsInChildren<Transform>(true))
                if (boneIndexOf.TryGetValue(t, out int bi) && usedBone[bi]) return false;
            Object.DestroyImmediate(rt.gameObject);
            return true;
        });
        // 지운 사슬은 bones 배열에서 null이 되므로 head로 대체 (가중치 0이라 영향 없음)
        for (int b = 0; b < bones.Length; b++) if (bones[b] == null) bones[b] = map["head"];

        var go = new GameObject("LongHair");
        go.transform.SetParent(root.transform, false);
        var mesh = new Mesh { name = "LongHair_Mesh" };
        mesh.indexFormat = n > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.vertices = verts; mesh.normals = nrms; mesh.uv = uvs; mesh.boneWeights = bw;
        mesh.subMeshCount = data.submeshes.Length;
        for (int s = 0; s < data.submeshes.Length; s++) mesh.SetTriangles(data.submeshes[s].triangles, s);
        var bp = new Matrix4x4[bones.Length];
        for (int b = 0; b < bones.Length; b++) bp[b] = bones[b].worldToLocalMatrix * go.transform.localToWorldMatrix;
        mesh.bindposes = bp;
        mesh.RecalculateBounds(); mesh.RecalculateTangents();
        string meshPath = Dir + "/LongHair_Mesh.asset";
        AssetDatabase.DeleteAsset(meshPath); AssetDatabase.CreateAsset(mesh, meshPath);

        // 4) 재질 (기존 머리 재질을 복사해 텍스처만 교체, 원래 앞머리는 원래 재질 그대로)
        var baseMat = AssetDatabase.LoadAssetAtPath<Material>(BaseMat);
        var mats = new Material[data.submeshes.Length];
        for (int s = 0; s < mats.Length; s++)
        {
            var sub = data.submeshes[s];
            if (sub.material == "ELF_BANGS") { mats[s] = baseMat; continue; }
            string texPath = Dir + "/" + sub.texture;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            var m = new Material(baseMat) { name = "M_LongHair_" + s };
            if (tex != null) { m.SetTexture("_BaseMap", tex); m.SetTexture("_MainTex", tex); }
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", 0f); // 양면 (VRoid 머리는 얇은 판이 많음)
            m.doubleSidedGI = true;
            if (sub.material.Contains("HairBack"))
            {
                // 뒤통수 밑판은 텍스처 알파로 머리 경계를 잘라낸다
                if (m.HasProperty("_AlphaClip")) m.SetFloat("_AlphaClip", 1f);
                if (m.HasProperty("_Cutoff")) m.SetFloat("_Cutoff", 0.5f);
                m.EnableKeyword("_ALPHATEST_ON");
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            }
            string mp = $"{Dir}/M_LongHair_{s}.mat";
            AssetDatabase.DeleteAsset(mp); AssetDatabase.CreateAsset(m, mp);
            mats[s] = m;
        }

        // 4) 렌더러 연결, 기존 머리 끄기
        int layer = root.layer;
        foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (r.name.StartsWith("Hair")) { layer = r.gameObject.layer; r.gameObject.SetActive(false); }
        go.layer = layer;
        var smr = go.AddComponent<SkinnedMeshRenderer>();
        smr.sharedMesh = mesh; smr.bones = bones; smr.sharedMaterials = mats;
        smr.localBounds = mesh.bounds;
        smr.updateWhenOffscreen = true; // 흔들림으로 머리끝이 원래 범위를 벗어나도 잘리지 않게

        // 5) MagicaCloth (BoneCloth) + 몸 콜라이더
        SetupMagicaCloth(root, hairRoots, map);

        var prefab = PrefabUtility.SaveAsPrefabAsset(root, OutPrefab);
        Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        Debug.Log($"[LongHair] 프리팹 저장: {OutPrefab} (정점 {n}, 서브메시 {mats.Length})");

        // 5) 씬 배치 (Proportioned 왼쪽)
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        GameObject srcObj = null; bool hadOld = false; Vector3 oldPos = Vector3.zero; Quaternion oldRot = Quaternion.identity; RuntimeAnimatorController oldCtrl = null;
        foreach (var g in scene.GetRootGameObjects())
        {
            if (g.name == SrcObjName) srcObj = g;
            if (g.name == NewObjName)
            {
                hadOld = true; oldPos = g.transform.position; oldRot = g.transform.rotation;
                var oa = g.GetComponent<Animator>(); if (oa != null) oldCtrl = oa.runtimeAnimatorController;
                Object.DestroyImmediate(g);
            }
        }
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        inst.name = NewObjName;
        var ia = inst.GetComponent<Animator>();
        if (hadOld) { inst.transform.SetPositionAndRotation(oldPos, oldRot); if (ia != null && oldCtrl != null) ia.runtimeAnimatorController = oldCtrl; }
        else if (srcObj != null)
        {
            inst.transform.SetPositionAndRotation(srcObj.transform.position + new Vector3(-1.2f, 0, 0), srcObj.transform.rotation);
            var sa = srcObj.GetComponent<Animator>();
            if (ia != null && sa != null) { ia.runtimeAnimatorController = sa.runtimeAnimatorController; ia.applyRootMotion = sa.applyRootMotion; }
        }
        EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene);
        Debug.Log("[LongHair] 씬에 배치: " + NewObjName);
    }

    static float HairRestore = 0.05f;
    // 뒷머리에서 뺄 콜라이더: 어깨(clavicle) 캡슐은 견갑 장식까지 포함해 커서 고개를 숙이면 머리 전체를 등에서 45° 들어 올림
    static string HairDrop = "clavicle_l,clavicle_r";   // 0.5배로 줄여도 장식 통과는 그대로고 움직인 뒤 다시 45° 들림 → 뒷머리에선 뺌
    // 어깨 캡슐 크기 비율: 견갑 장식까지 포함해 맞춘 크기 그대로(1)면 고개를 숙일 때 머리 전체가 장식 위에 얹혀 들림
    static float HairClavScale = 1f;
    const string PresetDir = "Assets/MagicaCloth2/Res/Preset/";

    // 콜라이더 반지름 자동 맞춤용: 몸·옷 메시를 월드 좌표로 구워 둔 것 (망토 정점은 제외)
    class BodySample { public Vector3[] pos; public Transform[] dom; }
    static List<BodySample> SampleBody(GameObject root)
    {
        var list = new List<BodySample>();
        foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
        {
            if (r.name.StartsWith("Hair") || r.name.StartsWith("LongHair") || r.name.StartsWith("Weapon") || r.sharedMesh == null) continue;
            var m = new Mesh(); r.BakeMesh(m, true);
            var v = m.vertices; var bw = r.sharedMesh.boneWeights; var bones = r.bones;
            var s = new BodySample { pos = new Vector3[v.Length], dom = new Transform[v.Length] };
            for (int i = 0; i < v.Length; i++)
            {
                s.pos[i] = r.transform.TransformPoint(v[i]);
                if (i < bw.Length) { var t = bones[bw[i].boneIndex0]; s.dom[i] = t != null && t.name.StartsWith("Cloth_") ? null : t; }
            }
            Object.DestroyImmediate(m);
            list.Add(s);
        }
        return list;
    }

    // 뼈 a→c 구간에 붙은 몸·옷 정점까지의 거리(80퍼센타일)로 캡슐 양끝 반지름을 정한다.
    // side를 주면 그쪽(예: 등 쪽) 정점만 본다 — 가슴처럼 한쪽만 튀어나온 곳 때문에 등 쪽이 부풀지 않게
    static (float, float) FitRadius(List<BodySample> body, Transform a, Transform c, float fallback, Vector3 side)
    {
        var d0 = new List<float>(); var d1 = new List<float>();
        Vector3 A = a.position, C = c.position, ax = C - A; float len2 = ax.sqrMagnitude;
        foreach (var s in body)
            for (int i = 0; i < s.pos.Length; i++)
            {
                if (s.dom[i] != a) continue;
                float t = Vector3.Dot(s.pos[i] - A, ax) / len2;
                if (t < 0.05f || t > 0.95f) continue;
                Vector3 off = s.pos[i] - (A + ax * t); float d = off.magnitude;
                if (side != Vector3.zero && Vector3.Dot(off, side) < 0.7f * d) continue;
                (t < 0.5f ? d0 : d1).Add(d);
            }
        float P(List<float> l) { if (l.Count < 8) return fallback; l.Sort(); return l[(int)(l.Count * 0.8f)]; }
        return (P(d0), P(d1));
    }

    // 흔들림: 머리(LongHair 프리셋)와 뒤 망토(Cape 프리셋)를 각각 BoneCloth로.
    // 콜라이더 반지름은 몸·옷 메시에서 자동으로 맞춘다. 세부 수치는 인스펙터의 Magica Cloth에서 조정.
    static void SetupMagicaCloth(GameObject root, List<Transform> hairRoots, Dictionary<string, Transform> map)
    {
        var body = SampleBody(root);

        Vector3 back = -root.transform.forward;
        MagicaCloth2.ColliderComponent Capsule(string prefix, string bone, string child, float fallback, Vector3 side = default, float scale = 1f)
        {
            if (!map.TryGetValue(bone, out var b) || !map.TryGetValue(child, out var c)) return null;
            var (r0, r1) = FitRadius(body, b, c, fallback, side);
            r0 *= scale; r1 *= scale;
            var go = new GameObject(prefix + "Collider_" + bone);
            go.transform.SetParent(b, false);
            var col = go.AddComponent<MagicaCloth2.MagicaCapsuleCollider>();
            Vector3 lp = c.localPosition; // 뼈 방향 = 자식 쪽 (UE 뼈대는 대부분 로컬 X축)
            int axis = Mathf.Abs(lp.x) >= Mathf.Abs(lp.y) && Mathf.Abs(lp.x) >= Mathf.Abs(lp.z) ? 0 : (Mathf.Abs(lp.y) >= Mathf.Abs(lp.z) ? 1 : 2);
            col.direction = (MagicaCloth2.MagicaCapsuleCollider.Direction)axis;
            // MagicaCloth 시작점 정렬 캡슐은 '방향의 반대쪽'으로 (길이 - 양끝 반지름)만큼 뻗는다
            // → 자식 뼈 쪽으로 뻗게 방향을 뒤집고, 길이에 양끝 반지름을 더해 끝 구의 중심이 자식 뼈에 오게
            col.reverseDirection = lp[axis] >= 0f;
            col.alignedOnCenter = false;
            col.radiusSeparation = Mathf.Abs(r0 - r1) > 0.002f;
            col.SetSize(r0, r1, Mathf.Abs(lp[axis]) + r0 + r1);
            Debug.Log($"[LongHair] {go.name}: 반지름 {r0 * 100f:F1}/{r1 * 100f:F1}cm, 길이 {Mathf.Abs(lp[axis]) * 100f:F1}cm");
            return col;
        }
        MagicaCloth2.ColliderComponent Sphere(string prefix, string bone, float r, Vector3 worldOffset)
        {
            if (!map.TryGetValue(bone, out var b)) return null;
            var go = new GameObject(prefix + "Collider_" + bone);
            go.transform.SetParent(b, false);
            go.transform.position = b.position + worldOffset;
            var col = go.AddComponent<MagicaCloth2.MagicaSphereCollider>();
            col.SetSize(r);
            return col;
        }
        MagicaCloth2.MagicaCloth Cloth(string name, string preset, List<Transform> roots, List<MagicaCloth2.ColliderComponent> cols,
                                       MagicaCloth2.ColliderCollisionConstraint.Mode mode, MagicaCloth2.CurveSerializeData radius,
                                       MagicaCloth2.RenderSetupData.BoneConnectionMode connection)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            var cloth = go.AddComponent<MagicaCloth2.MagicaCloth>();
            var sd = cloth.SerializeData;
            var json = AssetDatabase.LoadAssetAtPath<TextAsset>(PresetDir + preset);
            if (json != null) sd.ImportJson(json.text); else Debug.LogWarning("[LongHair] 프리셋 없음: " + preset);
            sd.clothType = MagicaCloth2.ClothProcess.ClothType.BoneCloth;
            sd.rootBones = roots;
            sd.connectionMode = connection;
            sd.colliderCollisionConstraint.mode = mode;
            sd.radius = radius;
            sd.colliderCollisionConstraint.colliderList = cols.FindAll(c => c != null);
            Debug.Log($"[LongHair] {name} ({preset}): 뼈 사슬 {roots.Count}개, 콜라이더 {sd.colliderCollisionConstraint.colliderList.Count}개");
            return cloth;
        }

        // 머리: 몸통(옷 포함)·목·머리·위팔
        if (hairRoots.Count > 0)
        {
            var hc = new List<MagicaCloth2.ColliderComponent>
            {
                Capsule("Hair", "spine_01", "spine_02", 0.10f, back),   // 허리 (머리끝이 닿는 곳)
                Capsule("Hair", "spine_02", "spine_03", 0.10f, back),   // 허리~가슴
                Capsule("Hair", "spine_03", "neck_01", 0.10f, back),    // 가슴~어깨
                Capsule("Hair", "neck_01", "head", 0.045f),       // 목
                Capsule("Hair", "clavicle_l", "upperarm_l", 0.05f, default, HairClavScale), // 어깨(견갑)
                Capsule("Hair", "clavicle_r", "upperarm_r", 0.05f, default, HairClavScale),
                Capsule("Hair", "upperarm_l", "lowerarm_l", 0.045f),
                Capsule("Hair", "upperarm_r", "lowerarm_r", 0.045f),
                Sphere("Hair", "head", 0.085f, Vector3.up * 0.08f), // 두개골
            };
            // 뒷머리 사슬(머리 뼈보다 5cm 이상 뒤)은 왼→오 순서로 가로로 이어 한 장처럼 움직이게 한다
            // (따로 놀면 등 곡면을 타고 양옆으로 갈라짐). 옆머리는 각자 따로.
            var head = map["head"];
            var backRoots = hairRoots.FindAll(t => Vector3.Dot(t.position - head.position, back) > 0.05f);
            backRoots.Sort((p, q) => Vector3.Dot(p.position, root.transform.right).CompareTo(Vector3.Dot(q.position, root.transform.right)));
            var sideRoots = hairRoots.FindAll(t => !backRoots.Contains(t));
            // 옆머리: 뼈는 다발 가운데, 다발 안쪽 면은 몸 쪽으로 더 나와 있다 → 입자 반지름 뿌리 2cm ~ 끝 5cm
            var hairRadius = new MagicaCloth2.CurveSerializeData(0.05f, 0.4f, 1.0f);
            if (backRoots.Count > 0)
            {
                // 가로 이음선은 등 곡면을 현(弦)처럼 가로질러 Edge 충돌이면 머리 전체가 등에서 들려 버린다 → 점(Point) 충돌.
                // 한 장으로 이어져 가운데가 몸에 덜 파고드므로 반지름은 1~2cm로 작게 (크게 하면 등에서 들뜸)
                var bc = Cloth("HairCloth_Back", "MC2_Preset_LongHair.json", backRoots, hc, MagicaCloth2.ColliderCollisionConstraint.Mode.Point,
                      new MagicaCloth2.CurveSerializeData(0.02f, 0.5f, 1.0f), backRoots.Count > 1 ? MagicaCloth2.RenderSetupData.BoneConnectionMode.SequentialNonLoopMesh : MagicaCloth2.RenderSetupData.BoneConnectionMode.Line);
                // 가로 이음은 간격만 유지하고 접히는 건 자유롭게 (삼각형 굽힘을 남기면 T포즈 모양 그대로 뻣뻣하게 들뜸)
                bc.SerializeData.triangleBendingConstraint.stiffness = 0f;
                if (HairDrop != "") bc.SerializeData.colliderCollisionConstraint.colliderList.RemoveAll(c => HairDrop.Split(',').Contains(c.transform.parent.name));
                // 원래(T포즈) 각도로 돌아가려는 힘. 고개를 숙이면 이 힘 때문에 머리가 등에서 뒤로 들림 → 약하게 해서 중력으로 내려오게
                bc.SerializeData.angleRestorationConstraint.stiffness.value = HairRestore;
            }
            // 옆머리 사슬은 흔들지 않고 머리에 고정 (사용자 결정)
        }

        // 뒤 망토(Cloth_Back_side_l/r 뼈 사슬): 엉덩이·허벅지·종아리
        var capeRoots = new List<Transform>();
        foreach (var n in new[] { "Cloth_Back_side_l", "Cloth_Back_side_r" }) if (map.TryGetValue(n, out var t)) capeRoots.Add(t);
        if (capeRoots.Count > 0)
        {
            var cc = new List<MagicaCloth2.ColliderComponent>
            {
                Capsule("Cape", "pelvis", "spine_01", 0.12f, back),
                Capsule("Cape", "thigh_l", "calf_l", 0.07f),
                Capsule("Cape", "thigh_r", "calf_r", 0.07f),
                Capsule("Cape", "calf_l", "foot_l", 0.05f),
                Capsule("Cape", "calf_r", "foot_r", 0.05f),
            };
            Cloth("CapeCloth", "MC2_Preset_Cape.json", capeRoots, cc, MagicaCloth2.ColliderCollisionConstraint.Mode.Edge,
                  new MagicaCloth2.CurveSerializeData(0.03f), MagicaCloth2.RenderSetupData.BoneConnectionMode.Line);
        }
    }

    // 배치 모드 미리보기: Proportioned와 LongHair를 정면·측면·후면으로
    public static void PreviewBatch()
    {
        string path = null; var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-previewOut") path = args[i + 1];
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        GameObject a = null, b = null;
        foreach (var g in scene.GetRootGameObjects()) { if (g.name == SrcObjName) a = g; if (g.name == NewObjName) b = g; }
        Vector3 mid = (a.transform.position + b.transform.position) * 0.5f + Vector3.up * 0.85f;
        Shot(mid, Vector3.forward, path.Replace(".png", "_front.png"), 1.0f);
        Shot(mid, Vector3.back, path.Replace(".png", "_back.png"), 1.0f);
        a.SetActive(false); // 측면·뒤 확대는 새 머리만
        Transform hb = null;
        foreach (var t in b.GetComponentsInChildren<Transform>(true)) if (t.name == "head") { hb = t; break; }
        Vector3 hc = (hb != null ? hb.position : b.transform.position + Vector3.up * 1.5f) + Vector3.up * 0.05f;
        Shot(hc, Vector3.forward, path.Replace(".png", "_face.png"), 0.25f);
        Shot(hc, Vector3.back, path.Replace(".png", "_headback.png"), 0.25f);
        Shot(hc, Vector3.right, path.Replace(".png", "_headside.png"), 0.25f);
        Shot(hc, Vector3.left, path.Replace(".png", "_headside2.png"), 0.25f);
        Shot(hc, Vector3.right, path.Replace(".png", "_ear_r.png"), 0.1f);
        Shot(hc, Vector3.left, path.Replace(".png", "_ear_l.png"), 0.1f);
        Shot(hc + Vector3.up * 0.06f, (Vector3.back + Vector3.up * 1.2f).normalized, path.Replace(".png", "_crown.png"), 0.14f);
        Shot(hc + Vector3.up * 0.06f, (Vector3.forward + Vector3.up * 1.2f).normalized, path.Replace(".png", "_crownf.png"), 0.14f);
        Shot(b.transform.position + Vector3.up * 1.15f, Vector3.right, path.Replace(".png", "_side.png"), 0.75f);
    }

    static void Shot(Vector3 center, Vector3 fromDir, string path, float size)
    {
        var camGo = new GameObject("PreviewCam"); var cam = camGo.AddComponent<Camera>();
        cam.orthographic = true; cam.orthographicSize = size;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.white;
        cam.transform.position = center + fromDir * 5f; cam.transform.LookAt(center);
        var rt = new RenderTexture(1200, 1000, 24); cam.targetTexture = rt; cam.Render();
        RenderTexture.active = rt; var tex = new Texture2D(1200, 1000, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1200, 1000), 0, 0); tex.Apply(); File.WriteAllBytes(path, tex.EncodeToPNG());
        RenderTexture.active = null; cam.targetTexture = null;
        Object.DestroyImmediate(camGo); Object.DestroyImmediate(rt); Object.DestroyImmediate(tex);
    }

    static double[,] Invert4(double[,] m)
    {
        var a = (double[,])m.Clone(); var inv = new double[4, 4];
        for (int i = 0; i < 4; i++) inv[i, i] = 1;
        for (int c = 0; c < 4; c++)
        {
            int p = c; for (int r = c + 1; r < 4; r++) if (System.Math.Abs(a[r, c]) > System.Math.Abs(a[p, c])) p = r;
            for (int k = 0; k < 4; k++) { (a[c, k], a[p, k]) = (a[p, k], a[c, k]); (inv[c, k], inv[p, k]) = (inv[p, k], inv[c, k]); }
            double d = a[c, c];
            for (int k = 0; k < 4; k++) { a[c, k] /= d; inv[c, k] /= d; }
            for (int r = 0; r < 4; r++)
            {
                if (r == c) continue; double f = a[r, c];
                for (int k = 0; k < 4; k++) { a[r, k] -= f * a[c, k]; inv[r, k] -= f * inv[c, k]; }
            }
        }
        return inv;
    }
}
