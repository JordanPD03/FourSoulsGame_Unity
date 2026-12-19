using DG.Tweening;
using UnityEngine;

/// <summary>
/// Efectos cortos sobre cartas del tablero (solo visuales, no tocan la posición ni la escala de la carta):
/// un anillo de luz que se expande y se desvanece. Se usa al activar un objeto, al dispararse su efecto y al recargarse.
/// </summary>
public static class BoardFx
{
    public static readonly Color ActivateColor = new Color(1f, 0.82f, 0.25f, 0.95f); // dorado: ↷ / $
    public static readonly Color TriggerColor = new Color(0.45f, 0.85f, 1f, 0.95f);  // celeste: efecto pasivo que entra en la cadena
    public static readonly Color RechargeColor = new Color(0.55f, 1f, 0.6f, 0.95f);  // verde: el objeto vuelve a estar listo

    private static Sprite s_ring;

    /// <summary>Anillo suave (borde luminoso con degradado hacia adentro) generado una sola vez.</summary>
    private static Sprite Ring()
    {
        if (s_ring != null) return s_ring;
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        float r = size * 0.5f;
        var px = new Color[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r; // 0 centro .. 1 borde
                float edge = Mathf.Clamp01(1f - Mathf.Abs(d - 0.86f) / 0.14f);   // aro en ~86% del radio
                float glow = Mathf.Clamp01((d - 0.45f) / 0.45f) * 0.35f;         // halo que se apaga hacia el centro
                float a = d > 1f ? 0f : Mathf.Max(edge, glow * (d <= 1f ? 1f : 0f));
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        tex.SetPixels(px);
        tex.Apply();
        s_ring = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        return s_ring;
    }

    /// <summary>Destello sobre la carta 't' del tablero (sigue a la carta mientras dura).</summary>
    public static void Burst(Transform t, Color color)
    {
        if (t == null) return;
        var sr = t.GetComponent<SpriteRenderer>();
        if (sr == null) sr = t.GetComponentInChildren<SpriteRenderer>();
        if (sr == null || !sr.enabled || !sr.gameObject.activeInHierarchy) return;
        var b = sr.bounds;
        float diameter = Mathf.Max(b.size.x, b.size.y) * 1.05f;

        var go = new GameObject("BoardFxBurst");
        go.transform.position = new Vector3(b.center.x, b.center.y, sr.transform.position.z - 0.5f);
        go.transform.SetParent(sr.transform, true); // si la carta gira o se mueve, el destello va con ella
        go.transform.rotation = Quaternion.identity;
        var ls = sr.transform.lossyScale;
        Vector3 unit = new Vector3(1f / Mathf.Max(0.0001f, Mathf.Abs(ls.x)), 1f / Mathf.Max(0.0001f, Mathf.Abs(ls.y)), 1f);
        Vector3 start = Vector3.Scale(unit, new Vector3(diameter * 0.75f, diameter * 0.75f, 1f));
        Vector3 end = Vector3.Scale(unit, new Vector3(diameter * 1.35f, diameter * 1.35f, 1f));
        go.transform.localScale = start;

        var ring = go.AddComponent<SpriteRenderer>();
        ring.sprite = Ring();
        ring.color = color;
        ring.sortingLayerID = sr.sortingLayerID;
        ring.sortingOrder = sr.sortingOrder + 30;

        var seq = DOTween.Sequence().SetLink(go).SetUpdate(true);
        seq.Append(go.transform.DOScale(end, 0.55f).SetEase(Ease.OutCubic));
        seq.Join(ring.DOFade(0f, 0.55f).SetEase(Ease.InQuad));
        seq.OnComplete(() => { if (go != null) Object.Destroy(go); });
        seq.OnKill(() => { if (go != null) Object.Destroy(go); });
    }
}
