using UnityEngine;

/// <summary>Crooked Penny: elige a un jugador, luego tira. 1-3: dobla sus ¢. 4-6: pierde todos sus ¢.</summary>
[CreateAssetMenu(fileName = "CrookedPennyEffect", menuName = "Four Souls/Effects/Crooked Penny")]
public class CrookedPennyEffect : CardEffect
{
    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        var who = target != null && target.targetPlayer != null ? target.targetPlayer : player;
        gameManager.RollDice(6, result =>
        {
            if (who == null || who.coins <= 0) return; // con 0¢ no hay nada que doblar ni perder
            if (result <= 3) gameManager.ChangePlayerCoins(who, who.coins);
            else gameManager.ChangePlayerCoins(who, -who.coins);
        }, player);
    }

    public override string GetDescription() => "Elige a un jugador y tira: 1-3 dobla sus ¢; 4-6 pierde todos sus ¢";
}
