using UnityEngine;

/// <summary>
/// Tipos de objetivos posibles para efectos que requieren selección
/// </summary>
public enum TargetType
{
    None = 0,
    DiscardPile = 1,
    Player = 2,
    Monster = 3,
    ChainLink = 4,   // un eslabón de la cadena (cartas de cancelar)
    Deck = 5,        // un mazo (Loot / Tesoros / Monstruos), p.ej. Sleight of Hand
    Item = 6,        // un objeto en el tablero de un jugador (recargar: The Left Hand); targetIndex = posición en la lista de opciones
}

/// <summary>
/// Información del objetivo seleccionado por el jugador
/// </summary>
[System.Serializable]
public class TargetSelection
{
    public TargetType targetType = TargetType.None;
    public PlayerData targetPlayer;     // Para objetivos de jugador
    public CardData targetMonsterCard;  // Para objetivos de monstruo (si se usa carta como proxy)
    public int targetLinkId = -1;        // Para objetivos de eslabón de la cadena (ChainLink)
    public DeckType targetDeck = DeckType.Loot; // Para objetivos de mazo
    public int targetIndex = -1;         // Para objetivos de objeto en el tablero: índice en la lista de opciones

    public static TargetSelection ForPlayer(PlayerData p)
    {
        return new TargetSelection { targetType = TargetType.Player, targetPlayer = p };
    }

    public static TargetSelection ForMonster(CardData m)
    {
        return new TargetSelection { targetType = TargetType.Monster, targetMonsterCard = m };
    }

    public static TargetSelection ForChainLink(int linkId)
    {
        return new TargetSelection { targetType = TargetType.ChainLink, targetLinkId = linkId };
    }

    public static TargetSelection ForDeck(DeckType d)
    {
        return new TargetSelection { targetType = TargetType.Deck, targetDeck = d };
    }

    public static TargetSelection ForDiscardPile()
    {
        return new TargetSelection { targetType = TargetType.DiscardPile };
    }
}
