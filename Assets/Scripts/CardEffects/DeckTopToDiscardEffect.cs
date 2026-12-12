using UnityEngine;

/// <summary>Pon la carta de la cima de un mazo al descarte</summary>
[CreateAssetMenu(fileName = "DeckTopToDiscardEffect", menuName = "Four Souls/Effects/Eternal - Deck Top To Discard")]
public class DeckTopToDiscardEffect : CardEffect
{

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginDeckTopToDiscard(player);
    }

    public override string GetDescription() => "Pon la carta de la cima de un mazo al descarte";
}
