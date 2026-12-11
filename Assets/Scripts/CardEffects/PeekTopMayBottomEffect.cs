using UnityEngine;

/// <summary>Trinket (Golden Horseshoe): mira la carta de la cima de un mazo; el dueño puede ponerla en el fondo.</summary>
[CreateAssetMenu(fileName = "PeekTopMayBottomEffect", menuName = "Four Souls/Effects/Trinket - Peek Top May Bottom")]
public class PeekTopMayBottomEffect : CardEffect
{
    public DeckType deck = DeckType.Treasure;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        var top = gameManager.PeekTopCard(deck);
        if (top == null) return;
        var d = deck;
        gameManager.BeginCardDecision(player, top, toBottom => { if (toBottom) gameManager.MoveTopCardToBottom(d); });
    }

    public override string GetDescription() => "Mira la carta de la cima del mazo; puedes ponerla en el fondo";
}
