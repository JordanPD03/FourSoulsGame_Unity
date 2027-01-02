using System;
using UnityEngine;

/// <summary>
/// Gira una carta del tablero entre 0° (lista) y 90° (tapeada/gastada) según CardData.isReady. Corre en Update (sin tweens):
/// ningún otro script puede dejarla a medio girar, y si el estado cambia sin que llegue un refresh igual converge al ángulo correcto.
/// </summary>
public class TapRotationDriver : MonoBehaviour
{
    private const float DegreesPerSecond = 90f / 0.35f;

    private CardData _item;
    private float _angle;
    private Action<float> _report;

    /// <summary>Cartas que se muestran derechas aunque estén gastadas (Anima Sola mientras The Revenant se quema encima). Al quitarla, gira sola a 90°.</summary>
    public static readonly System.Collections.Generic.HashSet<CardData> HeldUpright = new System.Collections.Generic.HashSet<CardData>();

    public void ForceAngle(float a) { _angle = a; Apply(); }

    public void Bind(CardData item, float startAngle, Action<float> report)
    {
        _item = item;
        _angle = startAngle;
        _report = report;
        enabled = true;
        Apply();
    }

    private void Update()
    {
        if (_item == null) return;
        float target = _item.isReady || HeldUpright.Contains(_item) ? 0f : 90f;
        if (HeldUpright.Contains(_item)) { if (!Mathf.Approximately(_angle, 0f)) ForceAngle(0f); return; }
        if (Mathf.Approximately(_angle, target)) return;
        // Suavizado (más lento cerca de los extremos) con velocidad mínima para que siempre llegue
        float remaining = Mathf.Abs(target - _angle);
        float speed = Mathf.Max(DegreesPerSecond * 0.35f, DegreesPerSecond * Mathf.Sin(Mathf.Clamp01(remaining / 90f) * Mathf.PI) * 1.4f);
        float before = _angle;
        _angle = Mathf.MoveTowards(_angle, target, speed * Time.unscaledDeltaTime);
        Apply();
        if (target == 0f && before > 0f && Mathf.Approximately(_angle, 0f)) BoardFx.Burst(transform, BoardFx.RechargeColor); // se recargó: destello verde
    }

    private void Apply()
    {
        transform.localRotation = Quaternion.Euler(0f, 0f, _angle);
        _report?.Invoke(_angle);
    }
}
