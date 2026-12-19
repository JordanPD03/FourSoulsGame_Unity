using UnityEngine;

/// <summary>Motas de luz blancas que suben flotando alrededor de una carta (como los monstruos benditos). Para las almas.</summary>
public class HolyMotesFx : MonoBehaviour
{
    public SpriteRenderer card;
    private const int Count = 16;
    private const float Life = 2.2f;
    private SpriteRenderer[] _motes;
    private float[] _age, _x, _size;

    /// <summary>Las motas viven en su propio objeto (sin escala): siguen a la carta y se borran solas cuando la carta desaparece.</summary>
    public static HolyMotesFx Attach(SpriteRenderer card)
    {
        var fx = new GameObject("HolyMotesFx").AddComponent<HolyMotesFx>();
        fx.card = card;
        return fx;
    }

    private void Start()
    {
        _motes = new SpriteRenderer[Count];
        _age = new float[Count]; _x = new float[Count]; _size = new float[Count];
        for (int i = 0; i < Count; i++)
        {
            var go = new GameObject("HolyMote" + i);
            go.transform.SetParent(transform, false);
            _motes[i] = go.AddComponent<SpriteRenderer>();
            _motes[i].sprite = RevealFx.MoteSprite();
            _motes[i].color = new Color(1f, 1f, 1f, 0f);
            Respawn(i, -Life * i / Count); // escalonadas
        }
    }

    private void Respawn(int i, float age)
    {
        _age[i] = age;
        _x[i] = Random.Range(-0.55f, 0.55f);
        _size[i] = Random.Range(0.035f, 0.075f);
    }

    private void LateUpdate()
    {
        if (card == null) { Destroy(gameObject); return; }
        if (_motes == null) return;
        var b = card.bounds;
        float w = b.size.x;
        for (int i = 0; i < Count; i++)
        {
            _age[i] += Time.unscaledDeltaTime;
            if (_age[i] >= Life) Respawn(i, 0f);
            var m = _motes[i];
            m.sortingLayerID = card.sortingLayerID;
            m.sortingOrder = card.sortingOrder + 5;
            if (_age[i] < 0f) { m.color = new Color(1f, 1f, 1f, 0f); continue; }
            float t = _age[i] / Life;
            float x = b.center.x + _x[i] * w + Mathf.Sin((_age[i] + i * 0.7f) * 2.6f) * w * 0.03f;
            float y = b.min.y + b.size.y * (0.1f + 1.05f * t);
            m.transform.position = new Vector3(x, y, b.center.z);
            float sw = m.sprite.bounds.size.x;
            float s = w * _size[i] * (1f - 0.3f * t) / Mathf.Max(0.0001f, sw);
            m.transform.localScale = new Vector3(s, s, 1f);
            m.color = new Color(1f, 1f, 1f, 0.9f * Mathf.Sin(t * Mathf.PI) * (0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 9f + i)));
        }
    }
}
