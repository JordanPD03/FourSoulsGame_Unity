using UnityEngine;

/// <summary>
/// Efecto visual sobre la carta del monstruo de un slot según su categoría:
///  - Maldito: humo morado que sube por encima de la carta.
///  - Bendito: halo de luz dorado flotando sobre la carta.
/// Se oculta mientras se elige un objetivo (para no tapar el resaltado de selección).
/// Solo visual: cada proceso lo dibuja a partir de su copia del monstruo.
/// </summary>
public class MonsterAuraFx : MonoBehaviour
{
    public MonsterSlot slot;

    private const int PuffCount = 9;
    private const float PuffLife = 2.6f;
    private static readonly Color SmokeColor = new Color(0.62f, 0.25f, 0.9f, 1f);
    private static readonly Color HaloColor = new Color(1f, 0.9f, 0.45f, 1f);

    private static Sprite s_puff, s_halo, s_glow;

    private Transform _root;
    private SpriteRenderer[] _puffs;
    private float[] _puffAge, _puffX, _puffSize;
    private SpriteRenderer _halo, _glow;
    // Bendito: motas de luz blancas que suben flotando
    private const int MoteCount = 10;
    private const float MoteLife = 2.4f;
    private SpriteRenderer[] _motes;
    private float[] _moteAge, _moteX, _moteSize;
    private MonsterAura _shown = MonsterAura.None;

    private int _shownDiceBonus;
    private int _shownAttack = int.MinValue;

    private void LateUpdate()
    {
        // Baby Haunt: el +1 al dado depende del turno; se refresca el número cuando cambia
        int db = slot != null && slot.CurrentMonster != null ? MonsterSlot.DiceBonusFor(slot.CurrentMonster) : 0;
        if (db != _shownDiceBonus && slot != null && slot.CurrentMonster != null) { _shownDiceBonus = db; slot.UpdateDiceDisplay(); }
        // Death's Head: el ataque de los demás cambia cuando entra / sale
        int atk = slot != null && slot.CurrentMonster != null ? GameManager.MonsterAttack(slot.CurrentMonster) : int.MinValue;
        if (atk != _shownAttack && slot != null && slot.CurrentMonster != null) { _shownAttack = atk; slot.UpdateAttackDisplay(); }

        var card = CardRenderer(out var monster);
        var aura = monster != null ? monster.monsterAura : MonsterAura.None;
        bool targeting = TargetingManager.Instance != null && TargetingManager.Instance.IsTargeting;
        if (card == null || !card.enabled || !card.gameObject.activeInHierarchy || targeting) aura = MonsterAura.None;

        if (aura != _shown) Show(aura);
        if (aura == MonsterAura.None) return;

        var b = card.bounds;
        int order = card.sortingOrder + 6;
        int layer = card.sortingLayerID;
        if (aura == MonsterAura.Cursed) UpdateSmoke(b, layer, order);
        else UpdateHalo(b, layer, order);
    }

    private SpriteRenderer CardRenderer(out CardData monster)
    {
        monster = slot != null ? slot.GetMonsterData() : null;
        if (monster == null) return null;
        var obj = slot.GetMonsterObject();
        if (obj == null) return null;
        var sr = obj.GetComponent<SpriteRenderer>();
        if (sr == null) sr = obj.GetComponentInChildren<SpriteRenderer>();
        return sr;
    }

    private void Show(MonsterAura aura)
    {
        _shown = aura;
        EnsureBuilt();
        bool smoke = aura == MonsterAura.Cursed, holy = aura == MonsterAura.Holy;
        foreach (var p in _puffs) p.gameObject.SetActive(smoke);
        _halo.gameObject.SetActive(holy);
        _glow.gameObject.SetActive(holy);
        foreach (var m in _motes) m.gameObject.SetActive(holy);
        if (holy) for (int i = 0; i < MoteCount; i++) RespawnMote(i, -MoteLife * i / MoteCount);
        if (smoke) for (int i = 0; i < PuffCount; i++) RespawnPuff(i, -PuffLife * i / PuffCount); // escalonados
    }

    // ---------------------------------------------------------------- Humo (maldito)

    private void RespawnPuff(int i, float age)
    {
        _puffAge[i] = age;
        _puffX[i] = Random.Range(-0.42f, 0.42f);
        _puffSize[i] = Random.Range(0.32f, 0.5f);
    }

    private void UpdateSmoke(Bounds b, int layer, int order)
    {
        float w = b.size.x, h = b.size.y;
        for (int i = 0; i < PuffCount; i++)
        {
            _puffAge[i] += Time.deltaTime;
            if (_puffAge[i] >= PuffLife) RespawnPuff(i, 0f);
            var p = _puffs[i];
            float t = Mathf.Clamp01(_puffAge[i] / PuffLife);
            if (_puffAge[i] < 0f) { p.color = Clear(SmokeColor); continue; }
            // Sube desde la mitad baja de la carta hasta pasar un poco su borde superior, ondulando
            float x = b.center.x + _puffX[i] * w + Mathf.Sin((_puffAge[i] + i) * 2.1f) * w * 0.05f;
            float y = b.min.y + h * (0.25f + 0.95f * t);
            p.transform.position = new Vector3(x, y, b.center.z);
            float size = w * _puffSize[i] * (0.6f + 0.8f * t);
            FitWidth(p, size);
            var c = SmokeColor; c.a = 0.5f * Mathf.Sin(t * Mathf.PI); // aparece y se desvanece
            p.color = c;
            p.sortingLayerID = layer; p.sortingOrder = order;
        }
    }

    // ---------------------------------------------------------------- Halo (bendito)

    private void UpdateHalo(Bounds b, int layer, int order)
    {
        float w = b.size.x;
        float bob = Mathf.Sin(Time.time * 2f) * b.size.y * 0.02f;
        var pos = new Vector3(b.center.x, b.max.y + b.size.y * 0.04f + bob, b.center.z);
        _halo.transform.position = pos;
        FitWidth(_halo, w * 0.62f);
        var hc = HaloColor; hc.a = 0.85f + 0.15f * Mathf.Sin(Time.time * 3f);
        _halo.color = hc;
        _halo.sortingLayerID = layer; _halo.sortingOrder = order + 1;

        _glow.transform.position = new Vector3(b.center.x, b.max.y - b.size.y * 0.06f, b.center.z);
        FitWidth(_glow, w * 1.25f);
        var gc = HaloColor; gc.a = 0.28f + 0.1f * Mathf.Sin(Time.time * 2.4f);
        _glow.color = gc;
        _glow.sortingLayerID = layer; _glow.sortingOrder = order;

        // Motas: nacen sobre la carta y suben hasta pasar su borde superior, titilando y desvaneciéndose
        for (int i = 0; i < MoteCount; i++)
        {
            _moteAge[i] += Time.deltaTime;
            if (_moteAge[i] >= MoteLife) RespawnMote(i, 0f);
            var m = _motes[i];
            if (_moteAge[i] < 0f) { m.color = Clear(Color.white); continue; }
            float t = _moteAge[i] / MoteLife;
            float x = b.center.x + _moteX[i] * w + Mathf.Sin((_moteAge[i] + i * 0.7f) * 2.6f) * w * 0.03f;
            float y = b.min.y + b.size.y * (0.15f + 1.0f * t);
            m.transform.position = new Vector3(x, y, b.center.z);
            FitWidth(m, w * _moteSize[i] * (1f - 0.3f * t));
            var c = Color.white; c.a = 0.9f * Mathf.Sin(t * Mathf.PI) * (0.75f + 0.25f * Mathf.Sin(Time.time * 9f + i));
            m.color = c;
            m.sortingLayerID = layer; m.sortingOrder = order + 2;
        }
    }

    private void RespawnMote(int i, float age)
    {
        _moteAge[i] = age;
        _moteX[i] = Random.Range(-0.45f, 0.45f);
        _moteSize[i] = Random.Range(0.035f, 0.07f);
    }

    // ---------------------------------------------------------------- Construcción

    private void EnsureBuilt()
    {
        if (_root != null) return;
        _root = new GameObject("MonsterAuraFx").transform;
        _root.SetParent(transform, false);
        if (s_puff == null) s_puff = MakeRadial(64, 0f, 1f, 1.6f);        // bola suave
        if (s_glow == null) s_glow = MakeRadial(128, 0f, 1f, 2.2f, 0.5f); // resplandor achatado
        if (s_halo == null) s_halo = MakeRing(160, 0.42f);
        _puffs = new SpriteRenderer[PuffCount];
        _puffAge = new float[PuffCount]; _puffX = new float[PuffCount]; _puffSize = new float[PuffCount];
        for (int i = 0; i < PuffCount; i++) _puffs[i] = NewSr("Smoke" + i, s_puff);
        _glow = NewSr("HolyGlow", s_glow);
        _halo = NewSr("Halo", s_halo);
        _motes = new SpriteRenderer[MoteCount];
        _moteAge = new float[MoteCount]; _moteX = new float[MoteCount]; _moteSize = new float[MoteCount];
        for (int i = 0; i < MoteCount; i++) _motes[i] = NewSr("HolyMote" + i, s_puff); // bola suave blanca
    }

    private SpriteRenderer NewSr(string name, Sprite s)
    {
        var go = new GameObject(name);
        go.transform.SetParent(_root, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = s;
        go.SetActive(false);
        return sr;
    }

    private static void FitWidth(SpriteRenderer sr, float worldWidth)
    {
        if (sr.sprite == null) return;
        float sw = sr.sprite.bounds.size.x;
        if (sw <= 0f) return;
        var parentScale = sr.transform.parent != null ? sr.transform.parent.lossyScale.x : 1f;
        float s = worldWidth / sw / Mathf.Max(0.0001f, Mathf.Abs(parentScale));
        sr.transform.localScale = new Vector3(s, s, 1f);
    }

    private static Color Clear(Color c) { c.a = 0f; return c; }

    /// <summary>Círculo (o elipse, con squashY) blanco con borde suave: alfa = (1 - r)^pow.</summary>
    private static Sprite MakeRadial(int size, float inner, float outer, float pow, float squashY = 1f)
    {
        int hgt = Mathf.Max(4, Mathf.RoundToInt(size * squashY));
        var tex = new Texture2D(size, hgt, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * hgt];
        for (int y = 0; y < hgt; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / hgt * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = r >= outer ? 0f : Mathf.Pow(1f - Mathf.InverseLerp(inner, outer, r), pow);
                px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
            }
        tex.SetPixels32(px); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, hgt), new Vector2(0.5f, 0.5f), 100f);
    }

    /// <summary>Anillo elíptico (halo visto en perspectiva) con brillo: banda nítida + resplandor alrededor.</summary>
    private static Sprite MakeRing(int size, float squashY)
    {
        int hgt = Mathf.Max(8, Mathf.RoundToInt(size * squashY));
        var tex = new Texture2D(size, hgt, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color32[size * hgt];
        for (int y = 0; y < hgt; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / hgt * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float d = Mathf.Abs(r - 0.78f);
                float band = Mathf.Clamp01(1f - d / 0.07f);                 // anillo
                float glow = Mathf.Pow(Mathf.Clamp01(1f - d / 0.22f), 2f) * 0.55f; // resplandor
                float a = Mathf.Max(band, glow);
                byte g = (byte)Mathf.RoundToInt(Mathf.Lerp(235, 255, band) );
                px[y * size + x] = new Color32(255, g, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
            }
        tex.SetPixels32(px); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, hgt), new Vector2(0.5f, 0.5f), 100f);
    }
}
