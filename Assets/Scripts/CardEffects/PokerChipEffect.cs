using UnityEngine;

/// <summary>
/// Trinket (Poker Chip): la primera vez en tu turno que ibas a ganar ¢, tira un dado: 1-3 en su lugar ganas 1¢; 4-6 ganas el doble.
/// Es un REEMPLAZO: la ganancia original se retiene y, al resolver la tirada, se otorga de una sola vez la cantidad final.
/// </summary>
[CreateAssetMenu(fileName = "PokerChipEffect", menuName = "Four Souls/Effects/Trinket - Poker Chip")]
public class PokerChipEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        var ctx = gameManager.CurrentTrigger; // se captura ahora: la tirada resuelve después, en otro eslabón
        if (ctx == null || ctx.amount <= 0) return;
        int amount = ctx.amount;
        gameManager.RollDice(6, result =>
        {
            int final = result <= 3 ? 1 : amount * 2; // 1-3: en su lugar 1¢; 4-6: el doble
            if (ctx.applyGain != null) ctx.applyGain(final);
            else gameManager.GainCoinsNoTrigger(player, final - amount); // sin reemplazo posible: ajusta la ganancia ya aplicada
        }, player);
    }

    public override string GetDescription() => "Tira: 1-3 ganas 1¢ en su lugar; 4-6 ganas el doble";
}
