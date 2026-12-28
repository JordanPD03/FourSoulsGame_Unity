using UnityEngine;

/// <summary>The Magician: el jugador elige el resultado (1..N) de la tirada pendiente de la cadena.</summary>
[CreateAssetMenu(fileName = "SetRollValueEffect", menuName = "Four Souls/Effects/Set Roll Value (Magician)")]
public class SetRollValueEffect : RollModifierEffect
{
    [Tooltip("0 = el jugador elige el número (The Magician); N = la tirada pasa a ser N (Libra: 3)")]
    public int fixedValue = 0;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null || gameManager.Chain.CurrentLink == null) return;
        if (fixedValue > 0) gameManager.SetRollTo(player, fixedValue);
        else gameManager.BeginRollValuePick(player);
    }

    protected override void ApplyToRoll(GameManager gameManager) { }

    public override string GetDescription() => fixedValue > 0 ? $"Cambia el resultado de una tirada a {fixedValue}" : "Cambia el resultado de una tirada a un número de tu elección";
}
