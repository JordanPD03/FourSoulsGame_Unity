using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Glitch: la carta se "rompe" en franjas horizontales que se desplazan a los lados (algunas teñidas de colores, con
/// fantasmas rojo/cian) y vuelve a su forma normal. Dos usos:
///  - Play: una ráfaga fuerte cuando Glitch copia un objeto o vuelve a ser él mismo.
///  - SetLooping: mientras el eterno está transformado, ráfagas cortas espontáneas cada cierto tiempo.
/// </summary>
public class GlitchFx : MonoBehaviour
{
    private static Sprite s_pixel;
    private static readonly Color[] Rainbow =
    {
        new Color(1f, 0.15f, 0.15f), new Color(1f, 0.6f, 0.1f), new Color(1f, 0.95f, 0.15f), new Color(0.35f, 1f, 0.2f),
        new Color(0.2f, 1f, 1f), new Color(0.2f, 0.35f, 1f), new Color(1f, 0.25f, 0.9f),
    };

    private SpriteRenderer _target;
    private bool _loop;
    private readonly List<GameObject> _pieces = new List<GameObject>();
    private readonly List<Sprite> _madeSprites = new List<Sprite>();
    private bool _hidingTarget;

    public static void Play(SpriteRenderer target, float duration = 0.8f)
    {
        if (target == null || !target.gameObject.activeInHierarchy) return;
        foreach (var old in target.GetComponentsInChildren<GlitchFx>()) if (!old._loop) old.Stop();
        var fx = Create(target, false);
        fx.StartCoroutine(fx.RunOnce(duration));
    }

    /// <summary>Activa/desactiva las ráfagas espontáneas sobre 'target' (el eterno de Glitch mientras copia otro objeto).</summary>
    public static void SetLooping(SpriteRenderer target, bool on)
    {
        if (target == null) return;
        GlitchFx loop = null;
        foreach (var fx in target.GetComponentsInChildren<GlitchFx>(true)) if (fx._loop) { loop = fx; break; }
        if (on == (loop != null)) return;
        if (!on) { loop.Stop(); return; }
        if (!target.gameObject.activeInHierarchy) return;
        var nfx = Create(target, true);
        nfx.StartCoroutine(nfx.RunLoop());
    }

    private static GlitchFx Create(SpriteRenderer target, bool loop)
    {
        var go = new GameObject(loop ? "GlitchLoop" : "GlitchFx");
        go.transform.SetParent(target.transform, false);
        var fx = go.AddComponent<GlitchFx>();
        fx._target = target;
        fx._loop = loop;
        return fx;
    }

    private static Sprite Pixel()
    {
        if (s_pixel == null)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            tex.SetPixel(0, 0, Color.white); tex.Apply();
            s_pixel = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);
        }
        return s_pixel;
    }

    // ---------------------------------------------------------------- Un fotograma de la distorsión

    /// <summary>Corta la carta en franjas y las desplaza. 'strength' 0..1: cuánto se desplazan y cuántas se tiñen.</summary>
    private void Frame(float strength)
    {
        ClearPieces();
        var s = _target != null ? _target.sprite : null;
        if (s == null || !_target.enabled || s.texture == null) { ShowTarget(); return; }
        HideTarget();
        Rect r = s.rect; float ppu = s.pixelsPerUnit; Vector2 pv = s.pivot;
        float widthU = r.width / ppu;
        // Cortes al azar de toda la altura (franjas de alto variable)
        var cuts = new List<float> { 0f, r.height };
        int n = Random.Range(6, 14);
        for (int i = 0; i < n; i++) cuts.Add(Random.Range(0f, r.height));
        cuts.Sort();
        int order = _target.sortingOrder + 1;
        for (int i = 0; i < cuts.Count - 1; i++)
        {
            float y0 = Mathf.Floor(cuts[i]), y1 = Mathf.Floor(cuts[i + 1]);
            if (y1 - y0 < 2f) continue;
            var sub = Sprite.Create(s.texture, new Rect(r.x, r.y + y0, r.width, y1 - y0), new Vector2(0.5f, 0.5f), ppu, 0, SpriteMeshType.FullRect);
            _madeSprites.Add(sub);
            float cx = (r.width * 0.5f - pv.x) / ppu, cy = ((y0 + y1) * 0.5f - pv.y) / ppu;
            bool shifted = Random.value < 0.35f + 0.5f * strength;
            float dx = shifted ? Random.Range(-1f, 1f) * widthU * Mathf.Lerp(0.04f, 0.22f, strength) : 0f;
            Color tint = Color.white;
            if (Random.value < 0.15f + 0.35f * strength) tint = Rainbow[Random.Range(0, Rainbow.Length)];
            AddPiece(sub, new Vector3(cx + dx, cy, -0.001f), tint, order + 1);
            // Fantasma rojo/cian: separación de canales en algunas franjas desplazadas
            if (shifted && Random.value < 0.5f)
            {
                float g = widthU * Random.Range(0.01f, 0.035f);
                AddPiece(sub, new Vector3(cx + dx - g, cy, -0.0005f), new Color(1f, 0.1f, 0.2f, 0.55f), order);
                AddPiece(sub, new Vector3(cx + dx + g, cy, -0.0005f), new Color(0.1f, 0.95f, 1f, 0.55f), order);
            }
        }
        // Algunos bloques de píxeles sueltos encima
        int blocks = Mathf.RoundToInt(Random.Range(0, 4) * strength);
        var bd = s.bounds;
        for (int i = 0; i < blocks; i++)
        {
            float w = bd.size.x * Random.Range(0.1f, 0.5f), h = bd.size.y * Random.Range(0.015f, 0.05f);
            var go = NewPiece(Pixel(), new Vector3(bd.center.x + Random.Range(-bd.size.x, bd.size.x) * 0.4f, bd.center.y + Random.Range(-bd.size.y, bd.size.y) * 0.45f, -0.002f),
                Rainbow[Random.Range(0, Rainbow.Length)] * new Color(1f, 1f, 1f, 0.85f), order + 3);
            go.transform.localScale = new Vector3(w, h, 1f);
        }
    }

    private void AddPiece(Sprite sp, Vector3 localPos, Color c, int order) => NewPiece(sp, localPos, c, order);

    private GameObject NewPiece(Sprite sp, Vector3 localPos, Color c, int order)
    {
        var go = new GameObject("slice");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = localPos;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sp;
        sr.color = c;
        sr.sortingLayerID = _target.sortingLayerID;
        sr.sortingOrder = order;
        _pieces.Add(go);
        return go;
    }

    private void ClearPieces()
    {
        foreach (var p in _pieces) if (p != null) Destroy(p);
        _pieces.Clear();
        foreach (var sp in _madeSprites) if (sp != null) Destroy(sp);
        _madeSprites.Clear();
    }

    private void HideTarget()
    {
        if (_target == null) return;
        var c = _target.color; c.a = 0f; _target.color = c; // se reafirma en cada fotograma (el tablero puede repintarla)
        _hidingTarget = true;
    }

    private void ShowTarget()
    {
        if (_target != null && _hidingTarget) { var c = _target.color; c.a = 1f; _target.color = c; }
        _hidingTarget = false;
    }

    private void Restore() { ClearPieces(); ShowTarget(); }

    // ---------------------------------------------------------------- Secuencias

    private IEnumerator Burst(float duration, float strength)
    {
        for (float t = 0f; t < duration && _target != null; )
        {
            Frame(strength * Random.Range(0.6f, 1f));
            float step = Random.Range(0.035f, 0.07f);
            yield return new WaitForSecondsRealtime(step); t += step;
            // a veces un fotograma limpio en medio (parpadeo)
            if (Random.value < 0.25f) { Restore(); float st = Random.Range(0.03f, 0.06f); yield return new WaitForSecondsRealtime(st); t += st; }
        }
        Restore();
    }

    private IEnumerator RunOnce(float duration)
    {
        yield return Burst(duration, 1f);
        Stop();
    }

    /// <summary>Espontáneo: la carta se ve normal y cada cierto tiempo (al azar) se rompe en franjas un instante.</summary>
    private IEnumerator RunLoop()
    {
        yield return new WaitForSecondsRealtime(Random.Range(0.5f, 2.5f)); // cada jugador con Glitch a su ritmo
        while (_target != null)
        {
            yield return Burst(Random.Range(0.15f, 0.4f), Random.Range(0.5f, 0.9f));
            if (_target != null && Random.value < 0.35f) // a veces un segundo tirón, como una señal que falla
            {
                yield return new WaitForSecondsRealtime(Random.Range(0.08f, 0.2f));
                yield return Burst(Random.Range(0.08f, 0.16f), 0.6f);
            }
            yield return new WaitForSecondsRealtime(Random.Range(2.5f, 6f));
        }
    }

    private void Stop()
    {
        StopAllCoroutines();
        Restore();
        _target = null;
        Destroy(gameObject);
    }

    private void OnDisable() { Restore(); }
    private void OnEnable() { if (_loop && _target != null) StartCoroutine(RunLoop()); } // la carta se ocultó y volvió: retoma las ráfagas
    private void OnDestroy() { Restore(); }
}
