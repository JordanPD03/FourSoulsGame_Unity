using UnityEngine;

/// <summary>Formas simples generadas en código (la fuente de los menús no tiene flechas ni triángulos).</summary>
public static class UiShapes
{
    private static Sprite s_arrowUp, s_triDown;

    /// <summary>Triángulo blanco con la punta hacia abajo (combo box), con borde suave.</summary>
    public static Sprite TriangleDown()
    {
        if (s_triDown != null) return s_triDown;
        const int W = 48, H = 32;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f;
                float t = (fy - 1f) / (H - 2f);            // 0 en la punta (abajo), 1 en la base (arriba)
                float half = Mathf.Clamp01(t) * (W * 0.5f - 1f);
                float d = Mathf.Min(half - Mathf.Abs(fx - W * 0.5f), (H - 1f) - fy, fy - 1f);
                px[y * W + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(d + 0.5f) * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply();
        s_triDown = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 100f);
        return s_triDown;
    }

    /// <summary>Flecha blanca hacia arriba (punta triangular + asta), con borde suave. Se tiñe con Image.color y se rota para otras direcciones.</summary>
    public static Sprite ArrowUp()
    {
        if (s_arrowUp != null) return s_arrowUp;
        const int W = 48, H = 60;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[W * H];
        const float headH = 28f, shaftW = 16f;
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                float fx = x + 0.5f, fy = y + 0.5f, cx = W * 0.5f;
                float d; // distancia con signo al borde (positiva = dentro)
                if (fy >= H - headH) // punta: triángulo de base W y alto headH
                {
                    float t = (H - fy) / headH; // 0 en la punta, 1 en la base
                    float half = t * (W * 0.5f - 1f);
                    d = Mathf.Min(half - Mathf.Abs(fx - cx), (H - 1f) - fy + 0.5f);
                }
                else // asta
                {
                    d = Mathf.Min(shaftW * 0.5f - Mathf.Abs(fx - cx), fy - 1f);
                }
                float a = Mathf.Clamp01(d + 0.5f);
                px[y * W + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        tex.SetPixels32(px);
        tex.Apply();
        s_arrowUp = Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 100f);
        return s_arrowUp;
    }
}
