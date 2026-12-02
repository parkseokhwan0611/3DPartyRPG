using UnityEngine;

// 데미지·회복·마나 텍스트 배치 규칙 (3DSingleRPG와 동일)
//  - 기준점에서 위아래로만 흩뿌림 → 연타 숫자가 겹치지 않음 (좌우 랜덤 없음, 맞은 자리 가운데)
//  - 카메라와 같은 방향을 봄 → 카메라 각도와 관계없이 정면으로 보이고, 숫자는 화면 위로 떠오름
public static class DamageTextPlacer
{
    public const float ScatterY = 0.35f;
    public const float ScatterX = 0f;

    public static void Place(Transform text, Vector3 basePos)
    {
        text.position = basePos + new Vector3(Random.Range(-ScatterX, ScatterX), Random.Range(-ScatterY, ScatterY), 0f);
        var cam = Camera.main;
        text.rotation = cam != null ? cam.transform.rotation : Quaternion.Euler(60f, 0f, 0f);
    }
}
