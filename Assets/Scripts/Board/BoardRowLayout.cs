using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

/// <summary>
/// Reparte una fila de espacios del tablero (monstruos / tienda) dentro del mismo ancho que ocupaban los espacios originales
/// de la escena. Hasta esa cantidad, cada espacio vuelve a su posición/tamaño original; con más, se reparten parejos entre el
/// primero y el último y se achican en la misma proporción (para que no se encimen).
/// </summary>
public class BoardRowLayout
{
    private readonly List<Vector3> _basePos = new List<Vector3>();
    private readonly List<Vector3> _baseScale = new List<Vector3>();
    public bool Captured { get; private set; }
    public int BaseCount => _basePos.Count;

    /// <summary>Guarda las posiciones/escala originales (una sola vez).</summary>
    public void Capture(IList<Transform> items)
    {
        if (Captured || items == null) return;
        foreach (var t in items)
        {
            if (t == null) continue;
            _basePos.Add(t.position);
            _baseScale.Add(t.localScale);
        }
        Captured = _basePos.Count > 0;
    }

    /// <summary>Escala/rotación de partida para un espacio nuevo (la del primer espacio original).</summary>
    public Vector3 TemplateScale => _baseScale.Count > 0 ? _baseScale[0] : Vector3.one;

    public const float AnimTime = 0.3f;

    /// <summary>Ancho de la carta respecto a la distancia original entre espacios (la carta ocupa ~85% y el resto es hueco).</summary>
    public float cardWidthRatio = 0.85f;
    /// <summary>Hueco entre cartas cuando hay espacios extra (fracción del ancho de la carta).</summary>
    public float extraGap = 0.1f;
    /// <summary>Margen a cada lado de la fila original que se puede usar (fracción de la distancia entre espacios).</summary>
    public float sideMargin = 0.6f;
    /// <summary>Margen antes del primer espacio y después del último (si son &lt; 0 se usa sideMargin). Permite correr la fila hacia un lado.</summary>
    public float startMargin = -1f, endMargin = -1f;

    /// <summary>Escala aplicada en el último reparto (1 = tamaño original).</summary>
    public float LastFactor { get; private set; } = 1f;

    public void Apply(IList<Transform> items, bool animate, System.Action<Transform> onPlaced = null)
    {
        if (!Captured || items == null || items.Count == 0) return;
        int n = items.Count, b = _basePos.Count;
        Vector3 first = _basePos[0], last = _basePos[b - 1];
        // Con más espacios que los de la escena: se usa todo el ancho libre de la fila (desde medio espacio antes del primero hasta
        // medio después del último), con un hueco chico entre cartas, y se achican solo lo necesario para que entren
        float f = 1f; Vector3 dir = Vector3.right; float step = 0f; Vector3 center = (first + last) * 0.5f;
        if (n > b && b > 1)
        {
            Vector3 span = last - first;
            float d = span.magnitude / (b - 1);            // distancia original entre espacios
            dir = span.normalized;
            float sm = startMargin >= 0f ? startMargin : sideMargin, em = endMargin >= 0f ? endMargin : sideMargin;
            float region = span.magnitude + (sm + em) * d;
            center = (first + last) * 0.5f + dir * ((em - sm) * 0.5f * d); // centro de la zona usable (corrida si los márgenes difieren)
            float w0 = cardWidthRatio * d;                 // ancho original de la carta
            f = Mathf.Min(1f, region / (w0 * ((1f + extraGap) * (n - 1) + 1f)));
            step = f * w0 * (1f + extraGap);
        }
        LastFactor = f;
        for (int i = 0; i < n; i++)
        {
            var t = items[i];
            if (t == null) continue;
            Vector3 pos = n <= b ? _basePos[i] : center + dir * (step * (i - (n - 1) * 0.5f));
            Vector3 sc = (i < b ? _baseScale[i] : _baseScale[0]) * f;
            pos.z = t.position.z;
            if (animate && Application.isPlaying)
            {
                var tt = t;
                DOTween.Kill(tt, false); // solo los tweens de este transform (punch/hover se rehacen solos)
                var seq = DOTween.Sequence().SetLink(tt.gameObject).SetTarget(tt);
                seq.Join(tt.DOMove(pos, AnimTime).SetEase(Ease.OutCubic));
                seq.Join(tt.DOScale(sc, AnimTime).SetEase(Ease.OutCubic));
                seq.OnComplete(() => onPlaced?.Invoke(tt));
            }
            else
            {
                t.position = pos;
                t.localScale = sc;
                onPlaced?.Invoke(t);
            }
        }
    }
}
