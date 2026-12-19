using UnityEngine;

/// <summary>
/// Nube de humo breve sobre un área del tablero (bocanadas que se expanden y se desvanecen). Solo visual; se destruye sola.
/// Uso: SmokePuffFx.Play(bounds, sortingLayerID, sortingOrder).
/// </summary>
public class SmokePuffFx : MonoBehaviour
{
    private const int PuffCount = 16;
    private const float Duration = 1.1f;
    private static readonly Color[] Tints = { new Color(0.72f, 0.68f, 0.78f), new Color(0.55f, 0.48f, 0.66f), new Color(0.85f, 0.83f, 0.88f) };
    private static Sprite s_puff;

    private SpriteRenderer[] _puffs;
    private Vector3[] _from, _to;
    private float[] _size, _delay;
    private float _t;

    public static void Play(Bounds area, int sortingLayerId, int sortingOrder)
    {
        var go = new GameObject("SmokePuffFx");
        go.transform.position = area.center;
        go.AddComponent<SmokePuffFx>().Init(area, sortingLayerId, sortingOrder);
    }

    private void Init(Bounds b, int layer, int order)
    {
        if (s_puff == null) s_puff = MakePuff(64);
        float w = b.size.x, h = b.size.y;
        _puffs = new SpriteRenderer[PuffCount];
        _from = new Vector3[PuffCount]; _to = new Vector3[PuffCount];
        _size = new float[PuffCount]; _delay = new float[PuffCount];
        for (int i = 0; i < PuffCount; i++)
        {
            var go = new GameObject("Puff" + i);
            go.transform.SetParent(transform, false);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = s_puff;
            sr.sortingLayerID = layer; sr.sortingOrder = order + (i % 3);
            sr.color = Clear(Tints[i % Tints.Length]);
            _puffs[i] = sr;
            var start = new Vector3(Random.Range(-0.3f, 0.3f) * w, Random.Range(-0.35f, 0.35f) * h, 0f);
            var dir = start.sqrMagnitude > 0.0001f ? start.normalized : (Vector3)Random.insideUnitCircle.normalized;
            _from[i] = b.center + start;
            _to[i] = b.center + start + dir * w * Random.Range(0.25f, 0.5f) + Vector3.up * h * Random.Range(0.05f, 0.25f);
            _size[i] = w * Random.Range(0.55f, 0.85f);
            _delay[i] = Random.Range(0f, 0.18f);
        }
    }

    private void Update()
    {
        _t += Time.deltaTime;
        for (int i = 0; i < _puffs.Length; i++)
        {
            float k = Mathf.Clamp01((_t - _delay[i]) / (Duration - _delay[i]));
            var sr = _puffs[i];
            if (_t < _delay[i]) continue;
            float e = 1f - (1f - k) * (1f - k); // sale rápido y frena
            sr.transform.position = Vector3.Lerp(_from[i], _to[i], e);
            float size = _size[i] * Mathf.Lerp(0.5f, 1.35f, e);
            float sw = Mathf.Max(0.0001f, s_puff.bounds.size.x);
            sr.transform.localScale = Vector3.one * (size / sw);
            sr.transform.localRotation = Quaternion.Euler(0f, 0f, (i * 37f) + k * 40f);
            var c = Tints[i % Tints.Length];
            c.a = k < 0.15f ? Mathf.Lerp(0f, 0.9f, k / 0.15f) : Mathf.Lerp(0.9f, 0f, (k - 0.15f) / 0.85f);
            sr.color = c;
        }
        if (_t >= Duration + 0.05f) Destroy(gameObject);
    }

    private static Color Clear(Color c) { c.a = 0f; return c; }

    /// <summary>Bocanada: círculo blanco de borde suave con algo de ruido para que no se vea perfecto.</summary>
    private static Sprite MakePuff(int n)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                float ang = Mathf.Atan2(dy, dx);
                float edge = 0.85f + 0.12f * Mathf.Sin(ang * 5f) + 0.05f * Mathf.Sin(ang * 11f + 1.3f); // contorno ondulado
                float r = Mathf.Sqrt(dx * dx + dy * dy) / edge;
                float a = Mathf.Pow(Mathf.Clamp01(1f - r), 0.8f);
                px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
    }
}
