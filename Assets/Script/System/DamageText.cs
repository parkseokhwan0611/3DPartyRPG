using UnityEngine;
using TMPro;

public class DamageText : MonoBehaviour
{
    public float moveSpeed = 2f;
    public float alphaSpeed = 1f;
    public float destroyTime = 1f;

    [Header("# 치명타 아이콘 (선택 — 비워두면 표시 안 함)")]
    [SerializeField] SpriteRenderer critIcon;
    [Tooltip("치명타 아이콘과 숫자 왼쪽 끝 사이 간격 (텍스트 로컬 단위)")]
    [SerializeField] float critIconGap = 0.1f;

    private TextMeshPro text;
    private Color alpha;
    private Color critIconAlpha;
    private bool isInitialized = false;
    private PoolAble poolAble;

    void Awake()
    {
        text     = GetComponent<TextMeshPro>();
        poolAble = GetComponent<PoolAble>(); // 없으면 null → Destroy fallback
    }

    public void Setup(float damageAmount)
    {
        Setup(damageAmount, Color.white);
    }

    public void Setup(float damageAmount, Color color, bool showMinus = false, bool isCrit = false)
    {
        if (text == null) text = GetComponent<TextMeshPro>();

        if (text == null)
        {
            Debug.LogError($"{gameObject.name} 프리팹에 TextMeshPro 컴포넌트가 없습니다!");
            return;
        }

        string prefix = showMinus ? "-" : "";
        text.text  = prefix + ((int)damageAmount).ToString();
        alpha      = color;
        alpha.a    = 1f;
        text.color = alpha;

        if (critIcon != null)
        {
            critIcon.gameObject.SetActive(isCrit);
            if (isCrit) PlaceCritIcon();
            critIconAlpha   = critIcon.color;
            critIconAlpha.a = 1f;
            critIcon.color  = critIconAlpha;
        }

        isInitialized = true;

        CancelInvoke(nameof(Release));
        Invoke(nameof(Release), destroyTime);
    }

    void Update()
    {
        if (!isInitialized || text == null) return;

        transform.Translate(Vector3.up * moveSpeed * Time.deltaTime);

        alpha.a    = Mathf.Lerp(alpha.a, 0, Time.deltaTime * alphaSpeed);
        text.color = alpha;

        if (critIcon != null && critIcon.gameObject.activeSelf)
        {
            critIconAlpha.a = Mathf.Lerp(critIconAlpha.a, 0, Time.deltaTime * alphaSpeed);
            critIcon.color  = critIconAlpha;
        }
    }

    // 숫자 왼쪽 끝 바로 옆에 아이콘을 붙임 (자릿수가 달라져도 간격 유지)
    void PlaceCritIcon()
    {
        text.ForceMeshUpdate();
        Bounds tb = text.textBounds;
        var t = critIcon.transform;
        float halfWidth = critIcon.sprite != null ? critIcon.sprite.bounds.extents.x * t.localScale.x : 0f;
        t.localPosition = new Vector3(tb.min.x - critIconGap - halfWidth, tb.center.y, t.localPosition.z);
    }

    private void Release()
    {
        isInitialized = false;
        if (poolAble != null)
            poolAble.ReleaseObject();
        else
            Destroy(gameObject);
    }
}
