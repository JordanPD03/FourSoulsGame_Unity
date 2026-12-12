using UnityEngine;

/// <summary>The Magician: el jugador elige el resultado (1..N) de la tirada pendiente de la cadena.</summary>
[CreateAssetMenu(fileName = "SetRollValueEffect", menuName = "Four Souls/Effects/Set Roll Value (Magician)")]
public class SetRollValueEffect : RollModifierEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null || gameManager.Chain.CurrentLink == null) return;
        gameManager.BeginRollValuePick(player);
    }

    protected override void ApplyToRoll(GameManager gameManager) { }

    public override string GetDescription() => "Cambia el resultado de una tirada a un número de tu elección";
}
