using UnityEngine;

/// <summary>Mira la carta de la cima de un mazo</summary>
[CreateAssetMenu(fileName = "PeekChosenDeckEffect", menuName = "Four Souls/Effects/Peek Top Of Chosen Deck")]
public class PeekChosenDeckEffect : CardEffect
{

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginPeekChosenDeck(player);
    }

    public override string GetDescription() => "Mira la carta de la cima de un mazo";
}
