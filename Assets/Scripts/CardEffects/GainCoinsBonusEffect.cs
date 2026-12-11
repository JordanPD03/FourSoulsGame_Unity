using UnityEngine;

/// <summary>Trinket (Counterfeit Penny): gana 'bonus' monedas extra. No vuelve a disparar triggers de monedas.</summary>
[CreateAssetMenu(fileName = "GainCoinsBonusEffect", menuName = "Four Souls/Effects/Trinket - Gain Coins Bonus")]
public class GainCoinsBonusEffect : CardEffect
{
    public int bonus = 1;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.GainCoinsNoTrigger(player, bonus);
    }

    public override string GetDescription() => $"Gana +{bonus}¢ extra";
}
