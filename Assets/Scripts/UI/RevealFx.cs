using DG.Tweening;
using UnityEngine;

/// <summary>
/// Piezas visuales de los revelados grandes (tesoro comprado, almas globales): resplandor suave detrás de la carta (como la carta
/// del ganador en la pantalla de victoria) y destello blanco con la silueta exacta de la carta (sin rectángulos que asomen por los bordes).
/// </summary>
public static class RevealFx
{
    private static Sprite s_glow, s_mote, s_rect;
    private static Material s_silhouette;
    private static bool s_silhouetteTried;

    public static Sprite GlowSprite() => s_glow != null ? s_glow : (s_glow = MakeRadial(256, 2.2f));
    public static Sprite MoteSprite() => s_mote != null ? s_mote : (s_mote = MakeRadial(64, 1.6f));

    /// <summary>Material que pinta solo la forma (alfa) del sprite con el color del renderer: la carta "se vuelve blanca".</summary>
    private static Material Silhouette()
    {
        if (!s_silhouetteTried)
        {
            s_silhouetteTried = true;
            var sh = Shader.Find("GUI/Text Shader");
            if (sh != null) s_silhouette = new Material(sh);
        }
        return s_silhouette;
    }

    /// <summary>Resplandor elíptico suave detrás de una carta de tamaño 'cardSize' (mundo). Empieza transparente.</summary>
    public static SpriteRenderer CreateGlow(Transform parent, Vector2 cardSize, Color color, int order)
    {
        var go = new GameObject("Glow");
        go.transform.SetParent(parent, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = GlowSprite();
        sr.sortingOrder = order;
        sr.color = new Color(color.r, color.g, color.b, 0f);
        float s = GlowSprite().bounds.size.x;
        go.transform.localScale = new Vector3(cardSize.x * 2.1f / s, cardSize.y * 1.7f / s, 1f);
        return sr;
    }

    /// <summary>Late suavemente (como la carta del ganador): se usa una vez revelada.</summary>
    public static void Pulse(SpriteRenderer glow)
    {
        if (glow == null) return;
        var t = glow.transform;
        t.DOScale(t.localScale * 1.1f, 1.1f).SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine).SetLink(glow.gameObject);
    }

    /// <summary>Capa blanca con la silueta de la carta (alfa 0 al crearla).</summary>
    public static SpriteRenderer CreateWhiteOut(Transform parent, Sprite cardSprite, float cardScale, Vector2 cardSize, int order)
    {
        var go = new GameObject("WhiteOut");
        go.transform.SetParent(parent, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sortingOrder = order;
        sr.color = new Color(1f, 1f, 1f, 0f);
        SetWhiteOutSprite(sr, cardSprite, cardScale, cardSize);
        return sr;
    }

    /// <summary>Al darse vuelta la carta: la silueta pasa a ser la del frente.</summary>
    public static void SetWhiteOutSprite(SpriteRenderer sr, Sprite cardSprite, float cardScale, Vector2 cardSize)
    {
        if (sr == null) return;
        var mat = Silhouette();
        if (mat != null && cardSprite != null)
        {
            sr.sprite = cardSprite;
            sr.sharedMaterial = mat;
            sr.transform.localScale = Vector3.one * cardScale;
        }
        else
        {
            // Sin el shader: rectángulo algo más chico que la carta para que no asome por las esquinas redondeadas
            if (s_rect == null)
            {
                var t = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                var px = new Color32[16]; for (int i = 0; i < 16; i++) px[i] = new Color32(255, 255, 255, 255);
                t.SetPixels32(px); t.Apply();
                s_rect = Sprite.Create(t, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
            }
            sr.sprite = s_rect;
            sr.transform.localScale = new Vector3(cardSize.x * 0.9f, cardSize.y * 0.93f, 1f);
        }
    }

    private static Sprite MakeRadial(int size, float pow)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = r >= 1f ? 0f : Mathf.Pow(1f - r, pow);
                px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
            }
        tex.SetPixels32(px); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }
}

