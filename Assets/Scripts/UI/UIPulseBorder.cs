using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Borde pulsante para elementos de UI seleccionables. Estándar de TODOS los efectos de selección del juego:
/// lo que se puede elegir tiene un borde que pulsa (verde claro), igual que los objetivos del tablero.
/// </summary>
public static class UIPulseBorder
{
    public static readonly Color DefaultColor = new Color(0.55f, 1f, 0.6f, 1f);

    /// <summary>Crea (o reactiva) el borde pulsante en 'target' (necesita un Graphic, p.ej. Image). Devuelve el Outline.</summary>
    public static Outline Apply(GameObject target, float distance = 5f)
    {
        if (target == null) return null;
        var o = target.GetComponent<Outline>();
        if (o == null) o = target.AddComponent<Outline>();
        o.effectDistance = new Vector2(distance, distance);
        var c = DefaultColor; c.a = 1f;
        o.effectColor = c;
        o.enabled = true;
        DOTween.Kill(o);
        DOTween.To(() => o.effectColor.a, a => { var col = o.effectColor; col.a = a; o.effectColor = col; }, 0.25f, 0.5f)
            .SetLoops(-1, LoopType.Yoyo).SetEase(Ease.InOutSine).SetUpdate(true).SetTarget(o).SetLink(target);
        return o;
    }

    public static void Remove(Outline o)
    {
        if (o == null) return;
        DOTween.Kill(o);
        o.enabled = false;
    }
}
