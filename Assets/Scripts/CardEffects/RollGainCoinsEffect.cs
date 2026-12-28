using UnityEngine;

/// <summary>Tira un dado y el dueño gana tantas monedas como el resultado (Holy Keeper Head: "Tira- gana X¢").</summary>
[CreateAssetMenu(fileName = "RollGainCoinsEffect", menuName = "Four Souls/Effects/Roll Gain Coins")]
public class RollGainCoinsEffect : CardEffect
{
    public int sides = 6;
    [Tooltip("Lootea X en vez de ganar X¢ (Black Bony: \"Tira- lootea X\")")]
    public bool lootInstead = false;
    [Tooltip("Primero se elige un jugador: ESE jugador gana los ¢ (Wooden Nickel)")]
    public bool chooseTarget = false;

    public override bool RequiresTarget => chooseTarget;
    public override TargetType[] AllowedTargets => chooseTarget ? new[] { TargetType.Player } : base.AllowedTargets;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        int mult = Mathf.Max(1, gameManager.CurrentRewardMultiplier); // Dinga: recompensa doble
        if (lootInstead) gameManager.RollDice(sides, result => gameManager.LootHoldingChain(player, result * mult), player);
        else
        {
            var who = chooseTarget && target != null && target.targetPlayer != null ? target.targetPlayer : player;
            gameManager.RollDice(sides, result => gameManager.ChangePlayerCoins(who, result * mult), player);
        }
    }

    public override string GetDescription() => lootInstead ? "Tira: lootea X" : "Tira: gana X¢";
}
