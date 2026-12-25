using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;

/// <summary>
/// Efectos cortos "blindados" para objetos que viven en el tablero (cartas, mazos, iconos).
///
/// El problema de los efectos de antes: hacían DOKill() y tomaban como base el valor ACTUAL (escala, posición, color).
/// Si el efecto anterior seguía a medias, esa base ya venía deformada y la carta se quedaba más grande, corrida o teñida
/// para siempre (y empeoraba con cada efecto). Aquí cada efecto guarda el valor de reposo del canal que toca (escala,
/// pose o color) y, pase lo que pase (termina, lo corta otro efecto, o alguien hace DOKill del objeto), lo deja
/// exactamente como estaba. Si llega otro efecto del mismo canal mientras uno sigue, se restaura primero y se parte
/// desde el reposo real.
/// </summary>
public static class SafeFx
{
    private enum Channel { Scale, Pose, Color }

    private sealed class Entry
    {
        public Tween tween;
        public Vector3 scale, pos;
        public Quaternion rot;
        public Color color;
    }

    private static readonly Dictionary<(int, Channel), Entry> s_active = new Dictionary<(int, Channel), Entry>();

    // ---------- Escala ----------

    /// <summary>Golpe de escala (DOPunchScale) que siempre vuelve a la escala de reposo.</summary>
    public static Tween Punch(Transform t, Vector3 punch, float duration, int vibrato = 6, float elasticity = 0.6f, bool unscaled = false)
    {
        if (t == null) return null;
        var e = Begin(t, Channel.Scale);
        var tw = t.DOPunchScale(punch, duration, vibrato, elasticity);
        return Track(t, Channel.Scale, e, tw, unscaled);
    }

    /// <summary>Golpe proporcional al tamaño (factor 0.1 = 10% más grande en el pico).</summary>
    public static Tween PunchRelative(Transform t, float factor, float duration, int vibrato = 6, float elasticity = 0.6f, bool unscaled = false)
    {
        if (t == null) return null;
        var e = Begin(t, Channel.Scale);
        var tw = t.DOPunchScale(e.scale * factor, duration, vibrato, elasticity);
        return Track(t, Channel.Scale, e, tw, unscaled);
    }

    /// <summary>Crece a reposo*factor y vuelve a reposo.</summary>
    public static Tween Pulse(Transform t, float factor, float up, float down, bool unscaled = false)
    {
        if (t == null) return null;
        var e = Begin(t, Channel.Scale);
        var seq = DOTween.Sequence();
        seq.Append(t.DOScale(e.scale * factor, up).SetEase(Ease.OutSine));
        seq.Append(t.DOScale(e.scale, down).SetEase(Ease.OutQuad));
        return Track(t, Channel.Scale, e, seq, unscaled);
    }

    // ---------- Pose (posición + rotación local) ----------

    /// <summary>Sacudida de posición que siempre vuelve a la posición/rotación de reposo.</summary>
    public static Tween Shake(Transform t, float duration, Vector3 strength, int vibrato = 20)
    {
        if (t == null) return null;
        var e = Begin(t, Channel.Pose);
        var tw = t.DOShakePosition(duration, strength, vibrato, 90f, false, true);
        return Track(t, Channel.Pose, e, tw, false);
    }

    /// <summary>Embestida: avanza 'offset' (local) girando 'rotZ' grados y regresa a la pose de reposo.</summary>
    public static Tween Lunge(Transform t, Vector3 offset, float rotZ, float forward, float back)
    {
        if (t == null) return null;
        var e = Begin(t, Channel.Pose);
        var seq = DOTween.Sequence();
        seq.Append(t.DOLocalMove(e.pos + offset, forward).SetEase(Ease.OutQuad));
        seq.Join(t.DOLocalRotateQuaternion(e.rot * Quaternion.Euler(0f, 0f, rotZ), forward).SetEase(Ease.OutQuad));
        seq.Append(t.DOLocalMove(e.pos, back).SetEase(Ease.InOutQuad));
        seq.Join(t.DOLocalRotateQuaternion(e.rot, back).SetEase(Ease.InOutQuad));
        return Track(t, Channel.Pose, e, seq, false);
    }

    // ---------- Color ----------

    /// <summary>Destello de color (ida y vuelta) que siempre devuelve el color de reposo.</summary>
    public static Tween Flash(SpriteRenderer sr, Color c, float half, int flashes = 1)
    {
        if (sr == null) return null;
        var e = BeginColor(sr);
        c.a = e.color.a;
        var tw = sr.DOColor(c, half).SetLoops(Mathf.Max(1, flashes) * 2, LoopType.Yoyo);
        return TrackColor(sr, e, tw);
    }

    /// <summary>Corta cualquier efecto blindado del objeto y lo deja en reposo (p. ej. antes de destruirlo o moverlo).</summary>
    public static void Settle(Transform t)
    {
        if (t == null) return;
        KillEntry(t.GetInstanceID(), Channel.Scale);
        KillEntry(t.GetInstanceID(), Channel.Pose);
        foreach (var sr in t.GetComponentsInChildren<SpriteRenderer>(true))
            if (sr != null) KillEntry(sr.GetInstanceID(), Channel.Color);
    }

    /// <summary>Corta un destello de color en curso y deja el color de reposo (antes de leer o cambiar el color "normal").</summary>
    public static void SettleColor(SpriteRenderer sr)
    {
        if (sr != null) KillEntry(sr.GetInstanceID(), Channel.Color);
    }

    // ---------- interno ----------

    private static void KillEntry(int id, Channel ch)
    {
        if (s_active.TryGetValue((id, ch), out var old) && old.tween != null && old.tween.IsActive())
            old.tween.Kill(); // su OnKill restaura el reposo y borra la entrada
        else s_active.Remove((id, ch));
    }

    private static Entry Begin(Transform t, Channel ch)
    {
        int id = t.GetInstanceID();
        KillEntry(id, ch); // si había uno a medias, vuelve al reposo ANTES de leerlo
        // Otro tween ajeno a medias (hover, la vuelta de la carta al repartirla...): se termina ya, para no tomar
        // como reposo un valor intermedio (p. ej. la carta a medio voltear, con el ancho casi en 0)
        if (DOTween.IsTweening(t)) t.DOComplete();
        return new Entry { scale = t.localScale, pos = t.localPosition, rot = t.localRotation };
    }

    private static Entry BeginColor(SpriteRenderer sr)
    {
        KillEntry(sr.GetInstanceID(), Channel.Color);
        return new Entry { color = sr.color };
    }

    private static Tween Track(Transform t, Channel ch, Entry e, Tween tw, bool unscaled)
    {
        var key = (t.GetInstanceID(), ch);
        e.tween = tw;
        s_active[key] = e;
        tw.SetLink(t.gameObject);
        if (unscaled) tw.SetUpdate(true);
        tw.OnKill(() =>
        {
            if (s_active.TryGetValue(key, out var cur) && cur == e) s_active.Remove(key);
            if (t == null) return;
            if (ch == Channel.Scale) t.localScale = e.scale;
            else { t.localPosition = e.pos; t.localRotation = e.rot; }
        });
        return tw;
    }

    private static Tween TrackColor(SpriteRenderer sr, Entry e, Tween tw)
    {
        var key = (sr.GetInstanceID(), Channel.Color);
        e.tween = tw;
        s_active[key] = e;
        tw.SetLink(sr.gameObject);
        tw.OnKill(() =>
        {
            if (s_active.TryGetValue(key, out var cur) && cur == e) s_active.Remove(key);
            if (sr != null) sr.color = e.color;
        });
        return tw;
    }
}
