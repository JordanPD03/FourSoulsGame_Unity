using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Dead Weight: dibuja el icono de "vetado" (con su resplandor rojo, como todo debufo) en el centro de cada carta silenciada del tablero:
/// monstruos en sus espacios y objetos en los tableros de los jugadores. Revisa el tablero unas veces por segundo.
/// </summary>
public class SilencedIcons : MonoBehaviour
{
    private static SilencedIcons s_instance;
    private static Sprite s_sprite;
    private const float ScanInterval = 0.25f;
    private const float SizeOfCardWidth = 0.55f;
    private static readonly Color GlowColor = new Color(1f, 0.15f, 0.12f, 1f);

    private readonly Dictionary<SpriteRenderer, GameObject> _icons = new Dictionary<SpriteRenderer, GameObject>();
    private readonly HashSet<SpriteRenderer> _want = new HashSet<SpriteRenderer>();
    private readonly List<SpriteRenderer> _drop = new List<SpriteRenderer>();
    private float _nextScan;

    public static void Ensure()
    {
        if (s_instance != null) return;
        var go = new GameObject("SilencedIcons");
        s_instance = go.AddComponent<SilencedIcons>();
    }

    private static Sprite IconSprite()
    {
        if (s_sprite == null) s_sprite = Resources.Load<Sprite>("Elementos/icon_vetado");
        return s_sprite;
    }

    private void Update()
    {
        // Resplandor que late (mismo rango que los bufos del tablero)
        float a = Mathf.Lerp(0.15f, 0.45f, 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3f)); // halo suave que late
        foreach (var kv in _icons)
        {
            if (kv.Value == null) continue;
            var glow = kv.Value.transform.childCount > 0 ? kv.Value.transform.GetChild(0).GetComponent<SpriteRenderer>() : null;
            if (glow != null) glow.color = new Color(GlowColor.r, GlowColor.g, GlowColor.b, a);
        }
        if (Time.unscaledTime < _nextScan) return;
        _nextScan = Time.unscaledTime + ScanInterval;
        Scan();
    }

    private void Scan()
    {
        _want.Clear();
        var mgr = MonsterSlotManager.Instance;
        if (mgr != null)
        {
            foreach (var slot in mgr.GetAllSlots())
            {
                if (slot == null || !slot.HasMonster()) continue;
                var m = slot.CurrentMonster;
                if (m == null || !m.silenced) continue;
                var top = slot.GetTopCardObject();
                var sr = top != null ? (top.GetComponent<SpriteRenderer>() ?? top.GetComponentInChildren<SpriteRenderer>()) : null;
                if (sr != null) _want.Add(sr);
            }
        }
        foreach (var pv in FindObjectsByType<PlayerItemPreview>(FindObjectsSortMode.None))
        {
            if (pv == null || pv.Card == null || !pv.Card.silenced) continue;
            var sr = pv.GetComponent<SpriteRenderer>();
            if (sr != null && sr.enabled) _want.Add(sr);
        }
        _drop.Clear();
        foreach (var kv in _icons) if (kv.Key == null || !_want.Contains(kv.Key)) _drop.Add(kv.Key);
        foreach (var k in _drop)
        {
            if (_icons.TryGetValue(k, out var go) && go != null) Destroy(go);
            _icons.Remove(k);
        }
        foreach (var sr in _want)
        {
            if (_icons.TryGetValue(sr, out var existing) && existing != null) { Fit(sr, existing); continue; }
            var icon = Create(sr);
            if (icon != null) _icons[sr] = icon;
        }
    }

    private static GameObject Create(SpriteRenderer card)
    {
        var sprite = IconSprite();
        if (sprite == null) { Debug.LogWarning("[SilencedIcons] No se encontró Resources/Elementos/icon_vetado"); return null; }
        var go = new GameObject("SilencedIcon");
        go.transform.SetParent(card.transform, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.sortingLayerID = card.sortingLayerID;
        sr.sortingOrder = card.sortingOrder + 8;
        // Resplandor: la misma silueta, un poco más grande, detrás del icono
        var glowGo = new GameObject("Glow");
        glowGo.transform.SetParent(go.transform, false);
        glowGo.transform.localScale = Vector3.one * 1.06f; // halo fino, sin reborde grueso
        var glow = glowGo.AddComponent<SpriteRenderer>();
        glow.sprite = sprite;
        glow.sortingLayerID = card.sortingLayerID;
        glow.sortingOrder = card.sortingOrder + 7;
        glow.color = new Color(GlowColor.r, GlowColor.g, GlowColor.b, 0.3f);
        Fit(card, go);
        return go;
    }

    /// <summary>El icono ocupa ~la mitad del ancho de la carta, en su centro (sigue el giro de la carta: objetos desactivados).</summary>
    private static void Fit(SpriteRenderer card, GameObject icon)
    {
        var sr = icon.GetComponent<SpriteRenderer>();
        if (card.sprite == null || sr == null || sr.sprite == null) return;
        float cardW = card.sprite.bounds.size.x;
        float iconW = sr.sprite.bounds.size.x;
        if (iconW <= 0.0001f) return;
        icon.transform.localPosition = new Vector3(card.sprite.bounds.center.x, card.sprite.bounds.center.y, -0.01f);
        icon.transform.localRotation = Quaternion.identity;
        icon.transform.localScale = Vector3.one * (cardW * SizeOfCardWidth / iconW);
        sr.sortingLayerID = card.sortingLayerID;
        sr.sortingOrder = card.sortingOrder + 8;
        var glow = icon.transform.childCount > 0 ? icon.transform.GetChild(0).GetComponent<SpriteRenderer>() : null;
        if (glow != null) { glow.sortingLayerID = card.sortingLayerID; glow.sortingOrder = card.sortingOrder + 7; }
    }
}
