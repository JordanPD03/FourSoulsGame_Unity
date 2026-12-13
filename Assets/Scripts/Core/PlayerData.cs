using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Datos de un jugador (independiente de la vista)
/// Serializable para sincronización en red
/// </summary>
[System.Serializable]
public class PlayerData
{
    public int playerId;
    public string playerName;
    public List<CardData> hand = new List<CardData>();
    public List<CardData> activeItems = new List<CardData>();
    public List<CardData> passiveItems = new List<CardData>();
    // Monstruos que otorgaron un alma al ser derrotados (esas cartas no van al descarte, se
    // quedan asociadas a este jugador para mostrarlas al hacer click en el icono de almas).
    public List<CardData> soulCards = new List<CardData>();
    
    // Stats de Four Souls
    public int health = 2;
    public int maxHealth = 2;
    public int attackBonusApplied = 0; // bonus de ataque de objetos (+N⚔) ya sumado a attackDamage (ver GameManager.ReconcilePassiveAttack)
    public int maxHealthBonusApplied = 0; // bonus de vida máxima de objetos (+N♥) ya sumado a maxHealth (ver GameManager.ReconcilePassiveMaxHealth)
    public int coins = 3;
    public int attackDamage = 1;
    public int souls = 0;
    
    // Estado
    public bool isDead = false;

    // Jugadas de Loot disponibles este turno (1 gratis al inicio de TU turno) y habilidad del
    // personaje ("juega una carta de loot adicional en este turno" / responder fuera de turno),
    // que se recarga al inicio de tu turno. Ver GameManager.CanPlayLoot.
    public int lootPlaysRemaining = 0;
    public bool characterAbilityReady = true;

    /// <summary>Escudo de Yum Heart: previene la próxima instancia de daño que reciba este turno.</summary>
    public bool damageShield = false;
    /// <summary>"+N a las tiradas de dado hasta el final del turno" (The Empress). Se reinicia al terminar el turno.</summary>
    public int tempRollBonus = 0;
    /// <summary>"+N de ataque hasta el final del turno" (bufo temporal: Empress, Blood Lust...). Solo para mostrarlo; el ataque real ya está sumado en attackDamage.</summary>
    public int tempAttackBonus = 0;
    /// <summary>"Previene el próximo N de daño este turno" (Dagaz): puntos de daño que aún absorbe. 0 = sin protección de este tipo.</summary>
    public int damagePrevention = 0;
    /// <summary>"Previene la próxima instancia de hasta N de daño este turno" (Guppy's Paw). 0 = sin escudo de este tipo.</summary>
    public int damageInstanceCap = 0;
    /// <summary>Solo servidor: de qué cartas viene cada bufo de tirada (cada una sale como eslabón en la cadena tras tirar).</summary>
    public List<KeyValuePair<CardData, int>> tempRollBuffs = new List<KeyValuePair<CardData, int>>();
    public CharacterType character;
    // false hasta que este jugador confirma (o se le resuelve) su elección real de personaje.
    // Mientras esté en false, PlayerBoardDisplay oculta la carta de personaje y el ítem eterno
    // en vez de mostrar el valor por defecto (Isaac) de este campo.
    public bool hasChosenCharacter = false;
    
    public PlayerData(int id, string name, CharacterType characterType = CharacterType.Isaac)
    {
        playerId = id;
        playerName = name;
        character = characterType;
        health = 2;
        maxHealth = 2;
        coins = 3;
        attackDamage = 1;
        souls = 0;
    }
    
    /// <summary>
    /// Verifica si el jugador puede realizar una acción en su turno
    /// </summary>
    public bool CanAct()
    {
        return !isDead;
    }
    
    /// <summary>
    /// Verifica si alcanzó la condición de victoria
    /// </summary>
    public bool HasWon()
    {
        return souls >= 4; // Four Souls = 4 almas para ganar
    }
    
    /// <summary>
    /// Agrega una carta a la mano
    /// </summary>
    public void AddCardToHand(CardData card)
    {
        if (card != null)
            hand.Add(card);
    }
    
    /// <summary>
    /// Remueve una carta de la mano
    /// </summary>
    public bool RemoveCardFromHand(CardData card)
    {
        return hand.Remove(card);
    }
    
    /// <summary>
    /// Descarta cartas hasta tener el límite (10 en Four Souls)
    /// </summary>
    public List<CardData> DiscardToHandLimit(int limit = 10)
    {
        List<CardData> discarded = new List<CardData>();
        
        while (hand.Count > limit)
        {
            // Por ahora descarta las últimas, luego será elección del jugador
            CardData card = hand[hand.Count - 1];
            hand.RemoveAt(hand.Count - 1);
            discarded.Add(card);
        }
        
        return discarded;
    }
}

/// <summary>
/// Personajes jugables de Four Souls
/// </summary>
public enum CharacterType
{
    Isaac,
    Magdalene,
    Cain,
    Judas,
    BlueBaby,
    Eve,
    Samson,
    Azazel,
    Lazarus,
    Eden,
    TheLost,
    Lilith,
    Keeper,
    Apollyon,
    TheForgotten
}
