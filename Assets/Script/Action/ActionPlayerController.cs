using UnityEngine;
using UnityEngine.InputSystem;

// 하데스식 조작: WASD 이동(카메라 기준), Space 회피(대시), 마우스 좌클릭 일반 공격(커서 방향).
// 이동은 CharacterController로 직접 처리하고, 애니메이터는 표시만 담당합니다(루트모션 끔).
[RequireComponent(typeof(CharacterController))]
public class ActionPlayerController : MonoBehaviour
{
    enum State { Move, Dash, Attack }

    [Header("이동")]
    [SerializeField] float moveSpeed = 6f;
    [SerializeField] float turnSpeed = 1080f;      // 도/초
    [SerializeField] float gravity = -25f;

    [Header("회피")]
    [SerializeField] float dashDistance = 4.5f;
    [SerializeField] float dashDuration = 0.18f;
    [SerializeField] float dashCooldown = 0.3f;    // 대시 종료 후 재사용 대기

    [Header("일반 공격")]
    [SerializeField] float attackDuration = 0.75f; // 이 시간 동안 이동 불가 (대시로 캔슬 가능)
    [SerializeField] float attackHitTime = 0.3f;   // 판정 발생 시점
    [SerializeField] float attackLunge = 0.6f;     // 공격 시 앞으로 내딛는 거리
    [SerializeField] float attackRange = 1.6f;
    [SerializeField] float attackRadius = 1.2f;
    [SerializeField] float attackDamage = 10f;
    [SerializeField] float attackAnimSpeed = 1f;   // 공격 중에만 애니메이션 배속
    [SerializeField] LayerMask hitMask = ~0;

    [Header("입력 버퍼")]
    [SerializeField] float inputBuffer = 0.15f;    // 행동 중 미리 누른 입력을 기억하는 시간

    [Header("참조")]
    [SerializeField] Transform cameraTransform;    // 비우면 Camera.main

    CharacterController cc;
    Animator anim;
    InputAction moveAction, dashAction, attackAction;

    State state = State.Move;
    float stateTimer, verticalVel, dashReadyTime;
    float dashBufferUntil = -1f, attackBufferUntil = -1f;
    bool hitDone;
    Vector3 dashDir, attackDir;

    static readonly int IsWalking = Animator.StringToHash("isWalking");
    static readonly int SpeedParam = Animator.StringToHash("speed");

    public bool IsInvincible => state == State.Dash;

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        anim = GetComponentInChildren<Animator>();
        if (anim != null)
        {
            anim.applyRootMotion = false;
            anim.SetFloat(SpeedParam, 1f);
        }
        if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;

        moveAction = new InputAction("Move", InputActionType.Value);
        moveAction.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
            .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
        dashAction = new InputAction("Dash", InputActionType.Button, "<Keyboard>/space");
        attackAction = new InputAction("Attack", InputActionType.Button, "<Mouse>/leftButton");
    }

    void OnEnable() { moveAction.Enable(); dashAction.Enable(); attackAction.Enable(); }
    void OnDisable() { moveAction.Disable(); dashAction.Disable(); attackAction.Disable(); }
    void OnDestroy() { moveAction.Dispose(); dashAction.Dispose(); attackAction.Dispose(); }

    void Update()
    {
        if (dashAction.WasPressedThisFrame()) dashBufferUntil = Time.time + inputBuffer;
        if (attackAction.WasPressedThisFrame()) attackBufferUntil = Time.time + inputBuffer;

        Vector3 moveDir = CameraRelative(moveAction.ReadValue<Vector2>());
        stateTimer += Time.deltaTime;

        // 대시는 이동·공격 중 언제든(쿨다운만 지나면) 발동 — 공격 캔슬 포함
        if (state != State.Dash && Time.time < dashBufferUntil && Time.time >= dashReadyTime)
            StartDash(moveDir);
        else if (state == State.Move && Time.time < attackBufferUntil)
            StartAttack();

        Vector3 horizontal = Vector3.zero;
        switch (state)
        {
            case State.Move:
                horizontal = moveDir * moveSpeed;
                if (moveDir.sqrMagnitude > 0.001f) FaceTowards(moveDir, turnSpeed);
                SetWalking(moveDir.sqrMagnitude > 0.001f);
                break;

            case State.Dash:
                horizontal = dashDir * (dashDistance / dashDuration);
                if (stateTimer >= dashDuration) EndDash(moveDir);
                break;

            case State.Attack:
                if (stateTimer < 0.1f) horizontal = attackDir * (attackLunge / 0.1f);
                if (!hitDone && stateTimer >= attackHitTime) { hitDone = true; DoHit(); }
                if (stateTimer >= attackDuration) EndAttack();
                break;
        }

        verticalVel = cc.isGrounded ? -2f : verticalVel + gravity * Time.deltaTime;
        cc.Move((horizontal + Vector3.up * verticalVel) * Time.deltaTime);
    }

    // ── 회피 ──
    void StartDash(Vector3 moveDir)
    {
        if (state == State.Attack) EndAttack();
        dashBufferUntil = -1f;
        dashDir = moveDir.sqrMagnitude > 0.001f ? moveDir : transform.forward;
        transform.rotation = Quaternion.LookRotation(dashDir);
        state = State.Dash;
        stateTimer = 0f;
        SetWalking(false);
        if (anim != null) anim.CrossFadeInFixedTime("Dash", 0.05f);
    }

    void EndDash(Vector3 moveDir)
    {
        state = State.Move;
        dashReadyTime = Time.time + dashCooldown;
        // Dash 상태에는 나가는 전이가 없어서 직접 돌려놓음
        bool moving = moveDir.sqrMagnitude > 0.001f;
        SetWalking(moving);
        if (anim != null) anim.CrossFadeInFixedTime(moving ? "Walk" : "Idle", 0.1f);
    }

    // ── 일반 공격 ──
    void StartAttack()
    {
        attackBufferUntil = -1f;
        attackDir = MouseDirection();
        transform.rotation = Quaternion.LookRotation(attackDir);
        state = State.Attack;
        stateTimer = 0f;
        hitDone = false;
        SetWalking(false);
        if (anim != null)
        {
            anim.speed = attackAnimSpeed;
            anim.CrossFadeInFixedTime("NormalAttack", 0.05f, 0, 0f);
        }
    }

    void EndAttack()
    {
        state = State.Move;
        if (anim != null) anim.speed = 1f;
    }

    void DoHit()
    {
        Vector3 center = transform.position + Vector3.up * 1f + transform.forward * attackRange;
        foreach (var col in Physics.OverlapSphere(center, attackRadius, hitMask, QueryTriggerInteraction.Ignore))
        {
            if (col.transform.IsChildOf(transform)) continue;
            var target = col.GetComponentInParent<IDamageable>();
            if (target != null) target.TakeDamage(attackDamage, gameObject);
        }
    }

    // ── 보조 ──
    Vector3 CameraRelative(Vector2 input)
    {
        if (input.sqrMagnitude < 0.01f) return Vector3.zero;
        Vector3 fwd = cameraTransform != null ? cameraTransform.forward : Vector3.forward;
        fwd.y = 0f; fwd.Normalize();
        Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
        return Vector3.ClampMagnitude(fwd * input.y + right * input.x, 1f);
    }

    // 마우스 커서가 가리키는 지면(플레이어 높이의 평면) 방향
    Vector3 MouseDirection()
    {
        var cam = cameraTransform != null ? cameraTransform.GetComponent<Camera>() : null;
        if (cam != null && Mouse.current != null)
        {
            Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());
            var plane = new Plane(Vector3.up, transform.position);
            if (plane.Raycast(ray, out float d))
            {
                Vector3 dir = ray.GetPoint(d) - transform.position;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.01f) return dir.normalized;
            }
        }
        return transform.forward;
    }

    void FaceTowards(Vector3 dir, float degPerSec)
    {
        var target = Quaternion.LookRotation(dir);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, target, degPerSec * Time.deltaTime);
    }

    void SetWalking(bool v)
    {
        if (anim != null) anim.SetBool(IsWalking, v);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position + Vector3.up * 1f + transform.forward * attackRange, attackRadius);
    }
}
