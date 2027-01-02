using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// La carta se quema de abajo hacia arriba: un frente irregular (dentado) sube con un brillo naranja, lenguas de fuego,
/// brasas y humo; lo que queda por debajo del frente desaparece y se ve lo que hay detrás (Anima Sola). The Revenant al morir.
/// </summary>
public static class CardBurnFx
{
    private static Sprite s_soft;
    private static Sprite s_flameSprite;
    private static Material s_flameMat;
    private static bool s_flameTried;

    /// <summary>
    /// Llama del pack Stylized Fire (Vefects): su máscara de forma, sus remolinos y su degradado de fuego (copiados en Resources/Fx)
    /// con el shader FourSouls/StylizedFlame. Si falta algo, se usan solo las partículas redondas.
    /// </summary>
    private static bool FlameReady(float cardLocalH)
    {
        if (!s_flameTried)
        {
            s_flameTried = true;
            var sh = Resources.Load<Shader>("Fx/StylizedFlame");
            var mask = Resources.Load<Texture2D>("Fx/FlameMask");
            var swirls = Resources.Load<Texture2D>("Fx/FlameSwirls");
            var lut = Resources.Load<Texture2D>("Fx/FlameLUT");
            if (sh != null && sh.isSupported && mask != null && swirls != null && lut != null)
            {
                s_flameMat = new Material(sh) { name = "StylizedFlame (runtime)" };
                s_flameMat.SetTexture("_NoiseTex", swirls);
                s_flameMat.SetTexture("_LUT", lut);
                // pivote abajo al centro: la llama nace en el borde y crece hacia arriba
                s_flameSprite = Sprite.Create(mask, new Rect(0, 0, mask.width, mask.height), new Vector2(0.5f, 0.12f), mask.width);
            }
            else Debug.LogWarning("[CardBurnFx] No se encontró la llama estilizada (Resources/Fx): se usan solo partículas");
        }
        return s_flameMat != null && s_flameSprite != null;
    }

    /// <summary>Partícula simple (llama, brasa o humo): sube, cambia de color y tamaño y se desvanece.</summary>
    private class Particle
    {
        public Transform t; public SpriteRenderer sr; public Vector2 vel; public float life, maxLife, size0, size1, alpha, drag;
        public float aspect = 1f; // alto / ancho (las llamas estilizadas son más altas que anchas)
        public bool stylized;      // llama del pack Stylized Fire: el alfa del color es su erosión (no un fundido)
        public Color c0, c1;
    }

    private static readonly Color FlameHot = new Color(1f, 0.97f, 0.75f), FlameMid = new Color(1f, 0.62f, 0.12f), FlameEnd = new Color(0.85f, 0.12f, 0.02f);

    /// <param name="onBurnt">Se llama apenas el fuego termina de consumir la carta (antes de que se apaguen las últimas partículas).</param>
    public static IEnumerator Burn(GameObject card, float duration = 1.3f, System.Action onBurnt = null)
    {
        if (card == null) yield break;
        var sr = card.GetComponent<SpriteRenderer>();
        if (sr == null) sr = card.GetComponentInChildren<SpriteRenderer>();
        if (sr == null || sr.sprite == null) yield break;
        var t = sr.transform;
        var b = sr.sprite.bounds; // espacio local de la carta

        // Vida / dado / ataque del monstruo: fuera durante la quema
        foreach (var tr in card.GetComponentsInChildren<Transform>(true)) if (tr != null && tr.name == "StatsContainer") tr.gameObject.SetActive(false);
        // La carta (y sus adornos de sprite) se recortan con el agujero; el resto (texto) se oculta
        foreach (var r in card.GetComponentsInChildren<Renderer>(true))
        {
            if (r is SpriteRenderer s) s.maskInteraction = SpriteMaskInteraction.VisibleOutsideMask;
            else r.enabled = false;
        }
        foreach (var cv in card.GetComponentsInChildren<Canvas>(true)) cv.enabled = false;
        foreach (var col in card.GetComponentsInChildren<Collider2D>(true)) col.enabled = false;

        float w = b.size.x, h = b.size.y;
        // Remolinos de las llamas: unas 2 vueltas de la textura a lo alto de la carta (en unidades de mundo)
        if (FlameReady(h)) s_flameMat.SetFloat("_NoiseScale", 1f / Mathf.Max(0.001f, h * Mathf.Abs(t.lossyScale.y) * 0.5f));
        // Frente irregular que sube (no una línea recta): un cuerpo rectangular + un borde dentado con su propio perfil de ruido
        float edgeH = h * 0.22f;
        var prof = EdgeProfile(out var edgeSprite);
        var body = NewChild(t, "BurnMaskBody").gameObject.AddComponent<SpriteMask>();
        body.sprite = White();
        var edge = NewChild(t, "BurnMaskEdge").gameObject.AddComponent<SpriteMask>();
        edge.sprite = edgeSprite;

        var parts = new List<Particle>();
        float el = 0f, flameAcc = 0f, emberAcc = 0f, smokeAcc = 0f, glowAcc = 0f, stylAcc = 0f;
        float bottom = b.min.y - h * 0.02f;
        while (el < duration)
        {
            if (card == null || t == null) break;
            float dt = GameClock.DeltaTime;
            el += dt;
            float k = Mathf.Clamp01(el / duration);
            // Base del borde dentado: empieza con todo el borde debajo de la carta y termina con todo por encima
            float baseY = (b.min.y - edgeH) + (h + edgeH) * k;

            float bodyH = Mathf.Max(0.0001f, baseY - bottom);
            body.transform.localPosition = new Vector3(b.center.x, bottom + bodyH * 0.5f, 0f);
            body.transform.localScale = new Vector3(w * 1.02f, bodyH, 1f);
            edge.transform.localPosition = new Vector3(b.center.x, baseY + edgeH * 0.5f, 0f);
            edge.transform.localScale = new Vector3(w * 1.02f / Width(edgeSprite), edgeH / Height(edgeSprite), 1f);

            // Punto del frente en una columna al azar (sigue el borde dentado): ahí nacen las llamas
            System.Func<Vector3> frontPoint = () =>
            {
                float u = Random.value;
                float fy = baseY + prof[Mathf.Clamp((int)(u * (prof.Length - 1)), 0, prof.Length - 1)] * edgeH;
                return new Vector3(b.min.x + u * w, fy, 0f);
            };
            System.Func<Vector3, bool> onCard = pt => pt.y >= b.min.y - h * 0.01f && pt.y <= b.max.y + h * 0.01f;

            // Llamas estilizadas (texturas de Vefects con nuestro shader): lenguas grandes que nacen en el borde y suben
            if (FlameReady(h))
            {
                stylAcc += dt;
                while (stylAcc > 0.012f)
                {
                    stylAcc -= 0.012f;
                    var q = frontPoint(); if (!onCard(q)) continue;
                    q.y -= h * 0.03f; // la base de la llama, un poco dentro de lo ya quemado
                    var p = Spawn(parts, t, sr, 7, q);
                    p.sr.sprite = s_flameSprite;
                    p.sr.sharedMaterial = s_flameMat;
                    p.stylized = true;
                    p.vel = new Vector2((Random.value - 0.5f) * h * 0.05f, h * (0.08f + Random.value * 0.12f));
                    p.maxLife = p.life = 0.35f + Random.value * 0.35f;
                    p.size0 = h * (0.09f + Random.value * 0.09f); p.size1 = p.size0 * 0.55f;
                    p.aspect = 1.5f + Random.value * 0.6f;
                    p.t.localRotation = Quaternion.Euler(0f, 0f, (Random.value - 0.5f) * 16f);
                    p.c0 = Color.white; p.c1 = Color.white; p.alpha = 1f; p.drag = 0.4f;
                }
            }
            // Brillo del borde que se está consumiendo: puntos naranjas pegados al frente
            glowAcc += dt;
            while (glowAcc > 0.003f)
            {
                glowAcc -= 0.003f;
                var q = frontPoint(); if (!onCard(q)) continue;
                var p = Spawn(parts, t, sr, 6, q);
                p.vel = new Vector2(0f, h * 0.03f);
                p.maxLife = p.life = 0.12f + Random.value * 0.1f;
                p.size0 = h * (0.035f + Random.value * 0.02f); p.size1 = h * 0.02f;
                p.c0 = new Color(1f, 0.75f, 0.25f); p.c1 = new Color(0.9f, 0.25f, 0.03f); p.alpha = 0.9f; p.drag = 0f;
            }
            // Llamas: lenguas que nacen en el frente y suben, se angostan y se mecen a los lados, del blanco-amarillo al rojo
            flameAcc += dt;
            float flameEvery = s_flameMat != null ? 0.012f : 0.004f; // con las llamas estilizadas, las redondas solo dan calor al borde
            while (flameAcc > flameEvery)
            {
                flameAcc -= flameEvery;
                var q = frontPoint(); if (!onCard(q)) continue;
                var p = Spawn(parts, t, sr, 7, q);
                p.vel = new Vector2((Random.value - 0.5f) * h * 0.16f, h * (0.3f + Random.value * 0.45f));
                p.maxLife = p.life = 0.15f + Random.value * 0.3f;
                p.size0 = h * (0.045f + Random.value * 0.065f); p.size1 = h * 0.008f;
                p.c0 = Random.value < 0.45f ? FlameHot : FlameMid; p.c1 = FlameEnd; p.alpha = 0.95f; p.drag = 0.5f;
            }
            // Brasas: chispas que saltan más alto
            emberAcc += dt;
            while (emberAcc > 0.03f)
            {
                emberAcc -= 0.03f;
                var q = frontPoint(); if (!onCard(q)) continue;
                var p = Spawn(parts, t, sr, 9, q);
                p.vel = new Vector2((Random.value - 0.5f) * h * 0.35f, h * (0.35f + Random.value * 0.5f));
                p.maxLife = p.life = 0.5f + Random.value * 0.5f;
                p.size0 = h * (0.012f + Random.value * 0.012f); p.size1 = h * 0.004f;
                p.c0 = new Color(1f, 0.9f, 0.45f); p.c1 = new Color(1f, 0.3f, 0.05f); p.alpha = 1f; p.drag = 0.6f;
            }
            // Un poco de humo gris que se abre y se desvanece
            smokeAcc += dt;
            while (smokeAcc > 0.045f)
            {
                smokeAcc -= 0.045f;
                var q = frontPoint(); if (!onCard(q)) continue;
                q.y += h * 0.05f;
                var p = Spawn(parts, t, sr, 8, q);
                p.vel = new Vector2((Random.value - 0.5f) * h * 0.1f, h * (0.18f + Random.value * 0.15f));
                p.maxLife = p.life = 0.8f + Random.value * 0.5f;
                p.size0 = h * 0.06f; p.size1 = h * (0.16f + Random.value * 0.08f);
                p.c0 = new Color(0.32f, 0.3f, 0.29f); p.c1 = new Color(0.55f, 0.55f, 0.55f); p.alpha = 0.35f; p.drag = 0.3f;
            }
            Tick(parts, dt);
            yield return null;
        }

        onBurnt?.Invoke();
        // El fuego se apaga: las últimas partículas terminan de subir
        float fade = 0f;
        while (parts.Count > 0 && fade < 1.5f)
        {
            float dt = GameClock.DeltaTime;
            fade += dt;
            Tick(parts, dt);
            yield return null;
        }
        foreach (var p in parts) if (p.t != null) Object.Destroy(p.t.gameObject);
        if (body != null) Object.Destroy(body.gameObject);
        if (edge != null) Object.Destroy(edge.gameObject);
        if (card != null) card.SetActive(false); // ya no queda nada de la carta (quien la llamó la destruye)
    }

    private static Particle Spawn(List<Particle> parts, Transform parent, SpriteRenderer over, int order, Vector3 localPos)
    {
        var p = new Particle();
        p.sr = NewSprite(parent, "BurnFx", Soft(), over, order);
        p.t = p.sr.transform;
        p.t.localPosition = localPos;
        parts.Add(p);
        return p;
    }

    private static void Tick(List<Particle> parts, float dt)
    {
        for (int i = parts.Count - 1; i >= 0; i--)
        {
            var p = parts[i];
            p.life -= dt;
            if (p.t == null || p.life <= 0f) { if (p.t != null) Object.Destroy(p.t.gameObject); parts.RemoveAt(i); continue; }
            p.vel *= Mathf.Max(0f, 1f - p.drag * dt);
            p.t.localPosition += (Vector3)(p.vel * dt);
            float age = 1f - p.life / p.maxLife; // 0 → 1
            float sz = Mathf.Lerp(p.size0, p.size1, age) / Width(p.sr.sprite);
            p.t.localScale = new Vector3(sz, sz * p.aspect, 1f);
            var c = Color.Lerp(p.c0, p.c1, age);
            if (p.stylized) c.a = Mathf.Clamp01(Mathf.Min(0.35f + age * 6f, 1f - Mathf.Pow(age, 1.6f))); // crece y se erosiona hasta apagarse
            else c.a = p.alpha * Mathf.Clamp01(Mathf.Min(age * 8f, (1f - age) * 2.2f)); // aparece rápido, se desvanece al final
            p.sr.color = c;
        }
    }

    private static Transform NewChild(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    private static SpriteRenderer NewSprite(Transform parent, string name, Sprite sprite, SpriteRenderer over, int orderOffset)
    {
        var s = NewChild(parent, name).gameObject.AddComponent<SpriteRenderer>();
        s.sprite = sprite;
        s.sortingLayerID = over.sortingLayerID;
        s.sortingOrder = over.sortingOrder + orderOffset;
        return s;
    }

    private static float Width(Sprite s) => s != null && s.bounds.size.x > 0f ? s.bounds.size.x : 1f;
    private static float Height(Sprite s) => s != null && s.bounds.size.y > 0f ? s.bounds.size.y : 1f;

    private static Sprite Make(Texture2D tex, float ppu)
    {
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), ppu);
    }

    private static Sprite s_white;

    private static Sprite White()
    {
        if (s_white != null) return s_white;
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
        var px = new Color[16];
        for (int i = 0; i < px.Length; i++) px[i] = Color.white;
        tex.SetPixels(px);
        return s_white = Make(tex, 4f);
    }

    /// <summary>
    /// Borde dentado del quemado: perfil de ruido (ondas grandes + dientes chicos), distinto en cada quema. El sprite es opaco
    /// por debajo del perfil (esa parte de la carta ya se quemó). Devuelve la altura del perfil (0..1) por columna.
    /// </summary>
    private static float[] EdgeProfile(out Sprite sprite)
    {
        const int W = 128, H = 64;
        var prof = new float[W];
        float o1 = Random.value * 100f, o2 = Random.value * 100f;
        for (int x = 0; x < W; x++)
        {
            float v = 0.6f * Mathf.PerlinNoise(o1 + x * 0.035f, 0.3f) + 0.3f * Mathf.PerlinNoise(o2 + x * 0.12f, 1.7f) + 0.1f * Mathf.PerlinNoise(o2 + x * 0.4f, 4.1f);
            prof[x] = Mathf.Clamp01(0.05f + v * 0.9f);
        }
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
        var px = new Color[W * H];
        for (int x = 0; x < W; x++)
            for (int y = 0; y < H; y++)
                px[y * W + x] = new Color(1f, 1f, 1f, (y + 0.5f) / H <= prof[x] ? 1f : 0f);
        tex.SetPixels(px);
        sprite = Make(tex, W);
        return prof;
    }

    private static Sprite Soft()
    {
        if (s_soft != null) return s_soft;
        const int S = 32;
        var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
        var px = new Color[S * S];
        float r = S * 0.5f;
        for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r)) / r;
                px[y * S + x] = new Color(1f, 1f, 1f, Mathf.Pow(Mathf.Clamp01(1f - d), 1.5f));
            }
        tex.SetPixels(px);
        return s_soft = Make(tex, S);
    }
}
