using UnityEngine;
using UnityEngine.InputSystem;

// 하데스식 고정 각도 쿼터뷰 카메라. 회전 없이 대상을 부드럽게 따라가고,
// 마우스 커서 쪽으로 살짝 시야를 밀어줍니다(lookAhead).
public class ActionCamera : MonoBehaviour
{
    [SerializeField] Transform target;
    [SerializeField] float pitch = 55f;            // 내려다보는 각도
    [SerializeField] float yaw = 0f;               // 하데스처럼 대각선 맵이면 45
    [SerializeField] float distance = 12f;
    [SerializeField] float fieldOfView = 35f;      // 좁은 화각 = 원근 왜곡이 적은 쿼터뷰 느낌
    [SerializeField] Vector3 targetOffset = new Vector3(0f, 1f, 0f);
    [SerializeField] float smoothTime = 0.2f;
    [SerializeField] float maxLag = 0.8f;          // 카메라가 대상보다 뒤처질 수 있는 최대 거리(m)
    [SerializeField] float lookAhead = 0f;         // 커서 방향으로 밀어주는 최대 거리(m). 0이면 끔

    Vector3 focus, focusVel;
    Camera cam;

    void Awake()
    {
        cam = GetComponent<Camera>();
        if (cam != null) cam.fieldOfView = fieldOfView;
        if (target == null)
        {
            var p = FindObjectOfType<ActionPlayerController>();
            if (p != null) target = p.transform;
        }
    }

    void Start()
    {
        if (target == null) return;
        focus = target.position + targetOffset;
        Apply();
    }

    void LateUpdate()
    {
        if (target == null) return;
        Vector3 goal = target.position + targetOffset + CursorOffset();
        focus = Vector3.SmoothDamp(focus, goal, ref focusVel, smoothTime);
        // 대시처럼 순간적으로 멀어질 때는 최대 지연 거리 안으로 끌어당김
        Vector3 lag = focus - goal;
        if (lag.magnitude > maxLag) focus = goal + lag.normalized * maxLag;
        Apply();
    }

    void Apply()
    {
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
    }

    // 화면 중앙→커서 벡터(-1~1)를 카메라 기준 지면 방향으로 변환
    Vector3 CursorOffset()
    {
        if (lookAhead <= 0f || cam == null || Mouse.current == null) return Vector3.zero;
        Vector2 m = Mouse.current.position.ReadValue();
        Vector2 n = new Vector2(m.x / Screen.width * 2f - 1f, m.y / Screen.height * 2f - 1f);
        n = Vector2.ClampMagnitude(n, 1f);
        Quaternion flat = Quaternion.Euler(0f, yaw, 0f);
        return flat * new Vector3(n.x, 0f, n.y) * lookAhead;
    }
}
