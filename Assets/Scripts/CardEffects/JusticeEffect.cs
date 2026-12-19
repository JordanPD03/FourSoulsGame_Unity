using UnityEngine;

/// <summary>Justice: elige un jugador; lootea y gana ¢ hasta tener tantas cartas y ¢ como él.</summary>
[CreateAssetMenu(fileName = "JusticeEffect", menuName = "Four Souls/Effects/Tarot - Justice")]
public class JusticeEffect : CardEffect
{
    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || player == null || target == null || target.targetPlayer == null) return;
        gameManager.ApplyJustice(player, target.targetPlayer);
    }

    public override string GetDescription() => "Lootea y gana ¢ hasta igualar las cartas en mano y ¢ del jugador elegido";
}
