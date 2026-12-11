using UnityEngine;

/// <summary>Donation Machine: el dueño da otro objeto no eterno al jugador objetivo y gana monedas.</summary>
[CreateAssetMenu(fileName = "DonateItemForCoinsEffect", menuName = "Four Souls/Effects/Donate Item For Coins")]
public class DonateItemForCoinsEffect : CardEffect
{
    public int coins = 8;

    public override bool RequiresTarget => true;
    public override TargetType[] AllowedTargets => new[] { TargetType.Player };

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        if (target == null || target.targetPlayer == null || target.targetPlayer == player) { Debug.LogWarning("[DonateItemForCoinsEffect] Sin jugador objetivo válido."); return; }
        gameManager.BeginDonation(player, card, target.targetPlayer, coins);
    }

    public override string GetDescription() => $"Dale otro objeto no eterno a otro jugador: ganas {coins}¢";
}
