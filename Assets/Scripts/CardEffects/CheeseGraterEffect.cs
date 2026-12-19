using UnityEngine;

[CreateAssetMenu(fileName = "CheeseGraterEffect", menuName = "Four Souls/Effects/Cheese Grater - Reveal Deck Top")]
public class CheeseGraterEffect : CardEffect
{
    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginCheeseGrater(player, card);
    }

    public override string GetDescription() => "Revela la cima de un mazo; déjala en la cima o ponla en el descarte";
}
