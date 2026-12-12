using UnityEngine;

/// <summary>Pon la carta de la cima de un descarte sobre la cima de su mazo</summary>
[CreateAssetMenu(fileName = "DiscardTopToDeckEffect", menuName = "Four Souls/Effects/Eternal - Discard Top To Deck")]
public class DiscardTopToDeckEffect : CardEffect
{

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginDiscardTopToDeck(player);
    }

    public override string GetDescription() => "Pon la carta de la cima de un descarte sobre la cima de su mazo";
}
