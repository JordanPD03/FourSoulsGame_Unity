using UnityEngine;

/// <summary>Godhead: cambia el resultado de una tirada de dado a 1 o 6.</summary>
[CreateAssetMenu(fileName = "GodheadEffect", menuName = "Four Souls/Effects/Godhead - Roll To 1 Or 6")]
public class GodheadEffect : RollModifierEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null || gameManager.Chain.CurrentLink == null) return;
        gameManager.BeginGodheadPick(player);
    }

    protected override void ApplyToRoll(GameManager gameManager) { }

    public override string GetDescription() => "Cambia el resultado de una tirada a 1 o 6";
}
