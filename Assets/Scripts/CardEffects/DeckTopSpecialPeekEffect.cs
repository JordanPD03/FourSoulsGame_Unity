using UnityEngine;

/// <summary>
/// Ouija Board (mode 1): revela las 4 cartas de la cima del mazo de monstruos; puedes poner un Evento revelado en un espacio que no esté
/// siendo atacado; el resto va al fondo al azar. More Options (mode 2): mira las 2 cartas de la cima del mazo de Tesoros (solo mirar).
/// </summary>
[CreateAssetMenu(fileName = "DeckTopSpecialPeekEffect", menuName = "Four Souls/Effects/Deck Top Special Peek (Ouija / More Options)")]
public class DeckTopSpecialPeekEffect : CardEffect
{
    [Tooltip("1 = Ouija Board, 2 = More Options (solo mirar)")] public int mode = 1;
    public DeckType deck = DeckType.Monster;
    public int count = 4;

    protected override void ExecuteInternal(PlayerData player, CardData card, GameManager gameManager, TargetSelection target)
    {
        if (player == null || gameManager == null) return;
        gameManager.BeginSpecialDeckPeek(player, card, deck, count, mode);
    }

    public override bool CanPlayNow(GameManager gameManager, PlayerData owner) => gameManager != null && gameManager.DeckCount(deck) > 0;

    public override string GetDescription() => mode == 1 ? $"Revela las {count} cartas de la cima del mazo de monstruos" : $"Mira las {count} cartas de la cima del mazo";
}
