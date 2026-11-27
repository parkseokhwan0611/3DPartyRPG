using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// 롱헤어 프리팹 흔들림 점검 (Play 모드 자동 실행) — 명령줄에서만 쓰는 개발용 도구.
//   Unity.exe -projectPath ... -executeMethod AnimeDarkElfClothTest.Run -clothTestOut <폴더>
// AnimeDarkElf 씬의 "AnimeDarkElf LongHair"를 달리기 → 급정지 → 반바퀴 회전 → 대기 순으로 움직이며
//  · 머리카락(목 아래) 정점이 몸·옷 표면 안으로 들어간 깊이
//  · 망토 정점이 몸(다리·엉덩이) 안으로 들어간 깊이
// 를 재서 로그(cloth_test.txt)와 스크린샷으로 남기고 종료한다.
[InitializeOnLoad]
public static class AnimeDarkElfClothTest
{
    const string Key = "AnimeDarkElfClothTest.Out";
    const string ScenePath = "Assets/AnimeDarkElf/AnimeDarkElf.unity";
    const string ObjName = "AnimeDarkElf LongHair";

    static AnimeDarkElfClothTest()
    {
        if (!string.IsNullOrEmpty(SessionState.GetString(Key, ""))) { EditorApplication.update -= Tick; EditorApplication.update += Tick; }
    }

    public static void Run()
    {
        string outDir = null; var args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-clothTestOut") outDir = args[i + 1];
        Directory.CreateDirectory(outDir);
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        SessionState.SetString(Key, outDir);
        EditorApplication.update -= Tick; EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    // ---- 상태 ----
    static GameObject _go; static float _t0 = -1; static Vector3 _p0; static Quaternion _r0;
    static readonly StringBuilder _log = new StringBuilder();
    static readonly HashSet<string> _shots = new HashSet<string>();
    static float _hairWorst, _capeWorst; static string _hairWorstAt = "", _capeWorstAt = "";
    static int _frame;

    static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        string outDir = SessionState.GetString(Key, "");
        if (_go == null)
        {
            _go = GameObject.Find(ObjName);
            if (_go == null) { Finish(outDir, "오브젝트를 찾지 못함: " + ObjName); return; }
            foreach (var g in _go.scene.GetRootGameObjects()) if (g != _go && g.GetComponent<Animator>() != null) g.SetActive(false);
            _t0 = Time.time; _p0 = _go.transform.position; _r0 = _go.transform.rotation;
            return;
        }
        float t = Time.time - _t0;
        // 동작: 0~2 대기, 2~3.5 앞으로 달리기(4m/s), 3.5 급정지, 4~4.6 반바퀴 회전, 이후 대기
        Vector3 fwd = _r0 * Vector3.forward;
        float run = Mathf.Clamp(t - 2f, 0f, 1.5f) * 4f;
        _go.transform.position = _p0 + fwd * run;
        float turn = Mathf.Clamp01((t - 4f) / 0.6f) * 180f;
        _go.transform.rotation = _r0 * Quaternion.Euler(0, turn, 0);

        // MagicaCloth는 카메라에 안 보이면 시뮬레이션을 멈추므로 메인 카메라가 캐릭터를 따라가게
        var mc = Camera.main;
        if (mc == null) { var cg = new GameObject("FollowCam") { tag = "MainCamera" }; mc = cg.AddComponent<Camera>(); }
        mc.transform.position = _go.transform.position + Vector3.up * 1.2f + (_r0 * Vector3.forward) * 4f;
        mc.transform.LookAt(_go.transform.position + Vector3.up * 1.0f);

        string phase = t < 2f ? "대기" : t < 3.5f ? "달리기" : t < 4f ? "급정지" : t < 4.6f ? "회전" : "대기2";
        if (t > 1f && (_frame++ % 3 == 0)) Measure(phase, t);

        Shot(outDir, t, 1.8f, "idle_back", Vector3.back, 0.9f, 1.05f);
        Shot(outDir, t, 1.8f, "idle_side", Vector3.right, 0.9f, 1.05f);
        Shot(outDir, t, 3.2f, "run_side", Vector3.right, 0.9f, 1.05f);
        Shot(outDir, t, 3.7f, "stop_side", Vector3.right, 0.9f, 1.05f);
        Shot(outDir, t, 4.35f, "turn_back", Vector3.back, 0.9f, 1.05f);
        Shot(outDir, t, 4.8f, "afterturn_back", Vector3.back, 0.9f, 1.05f);
        Shot(outDir, t, 7f, "rest_back", Vector3.back, 0.9f, 1.05f);
        Shot(outDir, t, 7f, "rest_side", Vector3.right, 0.9f, 1.05f);
        Shot(outDir, t, 7f, "rest_ear_r", Vector3.right, 0.12f, 1.52f);
        Shot(outDir, t, 7f, "rest_shoulder_r", new Vector3(0.7f, 0.2f, -0.7f), 0.3f, 1.35f);
        Shot(outDir, t, 7f, "rest_shoulder_l", new Vector3(-0.7f, 0.2f, -0.7f), 0.3f, 1.35f);
        Shot(outDir, t, 7f, "rest_ear_l", Vector3.left, 0.12f, 1.52f);
        if (t > 7.5f) Finish(outDir, null);
    }

    // 몸·옷 표면 대비 침투 깊이: 가장 가까운 표면 정점의 노멀 반대쪽으로 들어간 거리
    static void Measure(string phase, float t)
    {
        var bodyPos = new List<Vector3>(); var bodyN = new List<Vector3>(); var bodyIsLeg = new List<bool>(); var bodyTag = new List<string>();
        List<Vector3> hair = new List<Vector3>(), cape = new List<Vector3>();
        Transform neck = null, pelvis = null;
        foreach (var tr in _go.GetComponentsInChildren<Transform>()) { if (tr.name == "neck_01") neck = tr; if (tr.name == "pelvis") pelvis = tr; }
        var m = new Mesh();
        foreach (var r in _go.GetComponentsInChildren<SkinnedMeshRenderer>(false))
        {
            if (r.name.StartsWith("Weapon") || r.sharedMesh == null) continue;
            r.BakeMesh(m, true);
            var v = m.vertices; var n = m.normals; var mtx = r.transform.localToWorldMatrix;
            if (r.name == "LongHair")
            {
                foreach (var p in v) { var w = mtx.MultiplyPoint3x4(p); if (w.y < neck.position.y - 0.03f) hair.Add(w); }
                continue;
            }
            var bw = r.sharedMesh.boneWeights; var bones = r.bones;
            for (int i = 0; i < v.Length; i++)
            {
                var w = mtx.MultiplyPoint3x4(v[i]);
                string bn = i < bw.Length && bones[bw[i].boneIndex0] != null ? bones[bw[i].boneIndex0].name : "";
                if (bn.StartsWith("Cloth_")) { cape.Add(w); continue; }
                bodyPos.Add(w); bodyN.Add(mtx.MultiplyVector(n[i]).normalized);
                bodyIsLeg.Add(w.y < pelvis.position.y + 0.1f); bodyTag.Add(r.name + "/" + bn);
            }
        }
        Object.Destroy(m);

        // 공간 해시
        const float G = 0.03f;
        var grid = new Dictionary<Vector3Int, List<int>>();
        for (int i = 0; i < bodyPos.Count; i++)
        {
            var k = Vector3Int.FloorToInt(bodyPos[i] / G);
            if (!grid.TryGetValue(k, out var l)) grid[k] = l = new List<int>();
            l.Add(i);
        }
        int lastBest = -1;
        float Depth(Vector3 p, bool legOnly)
        {
            var k = Vector3Int.FloorToInt(p / G); int best = -1; float bd = 1e9f; lastBest = -1;
            for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                if (grid.TryGetValue(k + new Vector3Int(x, y, z), out var l))
                    foreach (var i in l)
                    {
                        if (legOnly && !bodyIsLeg[i]) continue;
                        float d = (bodyPos[i] - p).sqrMagnitude; if (d < bd) { bd = d; best = i; }
                    }
            if (best < 0) return 0f;
            lastBest = best;
            return Mathf.Max(0f, -Vector3.Dot(p - bodyPos[best], bodyN[best]));
        }
        int hairIn = 0; float hairMax = 0f;
        var where = new Dictionary<string, int>();
        foreach (var p in hair) { float d = Depth(p, false); if (d > 0.01f) { hairIn++; var tg = bodyTag[lastBest]; where[tg] = where.TryGetValue(tg, out var c0) ? c0 + 1 : 1; } hairMax = Mathf.Max(hairMax, d); }
        int capeIn = 0; float capeMax = 0f;
        foreach (var p in cape) { float d = Depth(p, true); if (d > 0.01f) { capeIn++; var tg = "cape>" + bodyTag[lastBest]; where[tg] = where.TryGetValue(tg, out var c1) ? c1 + 1 : 1; } capeMax = Mathf.Max(capeMax, d); }
        _log.AppendLine($"t={t:F2} {phase}\t머리 침투(>1cm) {hairIn}/{hair.Count}개 최대 {hairMax * 100f:F1}cm\t망토 침투 {capeIn}/{cape.Count}개 최대 {capeMax * 100f:F1}cm	위치 " + string.Join(", ", System.Linq.Enumerable.Select(System.Linq.Enumerable.Take(System.Linq.Enumerable.OrderByDescending(where, kv => kv.Value), 6), kv => kv.Key + " " + kv.Value)));
        // 망토 끝 뼈가 골반 기준으로 얼마나 움직였는지 (시뮬레이션 동작 확인)
        Transform tip = null, hip = null, htip = null;
        foreach (var tr in _go.GetComponentsInChildren<Transform>()) { if (tr.name == "Cloth_Back_side_l8") tip = tr; if (tr.name == "pelvis") hip = tr; if (tr.name == "J_Sec_Hair4_07") htip = tr; }
        Transform b6 = null, b8 = null, b7 = null;
        foreach (var tr in _go.GetComponentsInChildren<Transform>()) { if (tr.name == "J_Sec_Hair4_06") b6 = tr; if (tr.name == "J_Sec_Hair4_08") b8 = tr; if (tr.name == "J_Sec_Hair4_07") b7 = tr; }
        if (b6 != null && b8 != null && b7 != null && hip != null)
        {
            Vector3 p6 = hip.InverseTransformPoint(b6.position), p7 = hip.InverseTransformPoint(b7.position), p8 = hip.InverseTransformPoint(b8.position);
            Transform r7 = null; foreach (var tr in _go.GetComponentsInChildren<Transform>()) if (tr.name == "J_Sec_Hair2_07") r7 = tr;
            Transform sp = null; foreach (var tr in _go.GetComponentsInChildren<Transform>()) if (tr.name == "spine_02") sp = tr;
            if (r7 != null && sp != null)
            {
                float ang = Vector3.Angle(b7.position - r7.position, Vector3.down);
                Vector3 bk = -_go.transform.forward; bk.y = 0; bk.Normalize();
                _log.AppendLine($"   뒷머리 각도(수직 기준) {ang:F0}°  머리끝-spine_02 뒤쪽 거리 {Vector3.Dot(b7.position - sp.position, bk) * 100f:F1}cm");
            }
            _log.AppendLine($"   뒷머리끝 간격 06-08 {Vector3.Distance(b6.position, b8.position) * 100f:F1}cm  06 {p6 * 100f:F1} 07 {p7 * 100f:F1} 08 {p8 * 100f:F1}");
        }
        if (tip != null && hip != null) _log.AppendLine($"   망토끝(골반기준) {hip.InverseTransformPoint(tip.position) * 100f:F1}cm  머리끝(골반기준) {(htip != null ? hip.InverseTransformPoint(htip.position) * 100f : Vector3.zero):F1}");
        if (hairMax > _hairWorst) { _hairWorst = hairMax; _hairWorstAt = $"t={t:F2} {phase}"; }
        if (capeMax > _capeWorst) { _capeWorst = capeMax; _capeWorstAt = $"t={t:F2} {phase}"; }
    }

    static void Shot(string outDir, float t, float at, string name, Vector3 fromLocal, float size, float height)
    {
        if (t < at || _shots.Contains(name)) return;
        _shots.Add(name);
        Transform hips = null; foreach (var tr in _go.GetComponentsInChildren<Transform>()) if (tr.name == "pelvis") hips = tr;
        var center = new Vector3(hips.position.x, _go.transform.position.y, hips.position.z) + Vector3.up * height;
        Transform ul = null, ur = null;
        foreach (var tr in _go.GetComponentsInChildren<Transform>()) { if (tr.name == "upperarm_l") ul = tr; if (tr.name == "upperarm_r") ur = tr; }
        var bodyFwd = Vector3.ProjectOnPlane(Vector3.Cross(ur.position - ul.position, Vector3.up), Vector3.up).normalized;
        var dir = Quaternion.LookRotation(bodyFwd) * fromLocal; // 몸(어깨선)이 향한 방향 기준
        var camGo = new GameObject("TestCam"); var cam = camGo.AddComponent<Camera>();
        cam.orthographic = true; cam.orthographicSize = size;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.white;
        cam.transform.position = center + dir * 5f; cam.transform.LookAt(center);
        var rt = new RenderTexture(900, 1000, 24); cam.targetTexture = rt; cam.Render();
        RenderTexture.active = rt; var tex = new Texture2D(900, 1000, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 900, 1000), 0, 0); tex.Apply();
        File.WriteAllBytes(Path.Combine(outDir, name + ".png"), tex.EncodeToPNG());
        RenderTexture.active = null; cam.targetTexture = null;
        Object.Destroy(camGo); Object.Destroy(rt); Object.Destroy(tex);
    }

    static void Finish(string outDir, string error)
    {
        EditorApplication.update -= Tick;
        SessionState.EraseString(Key);
        var sb = new StringBuilder();
        if (error != null) sb.AppendLine("오류: " + error);
        sb.AppendLine($"머리 최대 침투 {_hairWorst * 100f:F1}cm ({_hairWorstAt}), 망토 최대 침투 {_capeWorst * 100f:F1}cm ({_capeWorstAt})");
        sb.Append(_log);
        File.WriteAllText(Path.Combine(outDir, "cloth_test.txt"), sb.ToString(), new UTF8Encoding(true));
        EditorApplication.ExitPlaymode();
        EditorApplication.Exit(0);
    }
}
