using UnityEngine;

/// <summary>Two of Diamonds: elige un jugador; gana X¢, donde X es el número de ¢ que tiene (se cuenta al resolverse).</summary>
[CreateAssetMenu(fileName = "DoubleCoinsEffect", menuName = "Four Souls/Effects/Two of Diamonds - Double Coins")]
public class DoubleCoinsEffect : CardEffect
{
    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (gameManager == null || target == null || target.targetPlayer == null) return;
        var p = target.targetPlayer;
        if (p.coins > 0) gameManager.ChangePlayerCoinsFromLoot(p, p.coins);
    }

    public override string GetDescription() => "Elige un jugador: gana tantos ¢ como tenga";
}
