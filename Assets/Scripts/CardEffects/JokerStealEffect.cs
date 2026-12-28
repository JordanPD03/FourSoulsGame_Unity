using UnityEngine;

/// <summary>Joker: mira la mano de un jugador; puedes robarle una carta de Loot.</summary>
[CreateAssetMenu(fileName = "JokerStealEffect", menuName = "Four Souls/Effects/Joker - Look At Hand And Steal")]
public class JokerStealEffect : CardEffect
{
    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };
    public override bool ExcludeSelfTarget => true;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null || target == null || target.targetPlayer == null || target.targetPlayer == player) return;
        gameManager.BeginDeadBird(player, target.targetPlayer, GameManager.HandStealJoker);
    }

    public override string GetDescription() => "Mira la mano de un jugador; puedes robarle una carta de Loot";
}
