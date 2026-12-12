using UnityEngine;

/// <summary>El Emperador / El Ermitaño: mira las 5 cartas de la cima de un mazo; pon 1 en la cima y el resto en el fondo.</summary>
[CreateAssetMenu(fileName = "DeckTopPickOneEffect", menuName = "Four Souls/Effects/Deck Top - Pick One")]
public class DeckTopPickOneEffect : CardEffect
{
    public DeckType deck = DeckType.Monster;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginDeckRearrange(player, deck, card, pickOne: true);
    }

    public override string GetDescription() => "Mira las 5 cartas de la cima de un mazo: pon 1 en la cima y el resto en el fondo";
}
