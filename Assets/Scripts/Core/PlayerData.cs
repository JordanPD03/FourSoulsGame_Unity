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
    // Mom! (+2 almas): almas de más que vale una carta de soulCards (cardId -> extra). Al destruir/robar un alma
    // de esa carta solo se quita una y la carta se queda mostrándose mientras le quede alguna.
    public Dictionary<int, int> extraSoulsOnCard = new Dictionary<int, int>();
    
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
    public bool damageReduceTo1 = false; // Mom's Bra: la próxima instancia de daño se reduce a 1
    public bool holyCardShield = false; // Holy Card: la próxima vez que fuera a morir este turno, se previene la muerte
    public bool jailShield = false; // Get Out of Jail Card: hasta el final del turno los otros no juegan Loot ni activan objetos (como Trinity Shield)
    public bool lemonMishapActive = false; // Lemon Mishap activado por este jugador (bufo hasta el final del turno)
    public int bonusLootPlays = 0; // Library Card: jugadas de Loot extra este turno (solo en tu turno)
    public int nextAttackRollMod = 0; // Parabite / Round Worm / Polycephalus: +N/-N a la próxima tirada de ataque este turno (solo servidor)
    public int attackedMonsterDiceMod = 0; // Pills!: los monstruos que ataque tienen +N/-N al dado hasta el final del turno
    /// <summary>"+N♥ hasta el final del turno" (The Lovers, The Chariot): se suma a la vida máxima y se quita al terminar el turno.</summary>
    public int tempHealthBonus = 0;
    public bool lemegetonDestroyPending = false; // Lemegeton: al final de su turno destruye UN objeto no eterno propio (solo servidor)
    // Box!: cualquier cantidad de cartas de Loot hasta el final del turno. Blank Card: copia la próxima carta de Loot jugada este turno
    public bool unlimitedLootPlays = false;
    public bool blankCardPending = false;
    // Servidor: jugadas de Loot extra (Belly Button) ya sumadas este turno
    public int extraLootPlaysGranted = 0;
    // Servidor: ataques extra de objetos (Champion Belt, Bum-Bo!) ya sumados este turno
    public int extraAttacksGranted = 0;
    /// <summary>Ataques adicionales opcionales ("puede atacar una vez adicional") concedidos este turno (servidor).</summary>
    public int optionalExtraAttacks = 0;
    /// <summary>Indicador de espada dorada: ataques adicionales opcionales que aún puede usar (15 = ilimitados). Se replica.</summary>
    public int extraAttacksBadge = 0;
    /// <summary>Compost activados por este jugador que aún no se usaron (el próximo looteo de cualquiera sale del descarte). Se replica.</summary>
    public int compostPending = 0;
    /// <summary>Crystal Ball: número elegido para la próxima tirada (0 = ninguno). Se replica.</summary>
    public int crystalBallNumber = 0;
    public int telepathyNumber = 0;   // Telepathy for Dummies: resultado de su tirada de inicio de turno (bufo para su próxima tirada)
    public int redCandleNumber = 0;   // Red Candle: número elegido (hasta el final del turno)
    public bool siblingMarked = false;
    public bool siblingAttacking = false; // Sibling Rivalry: está tirando junto al ataque en curso (debufo hasta que termine o se cancele)  // Sibling Rivalry: se une al próximo ataque del jugador activo este turno (debufo)
    public int mutantSpiderPending = 0; // Mutant Spider activado: la próxima tirada (de cualquiera) se hace con 4 dados
    /// <summary>Two of Clubs: copias activas este turno (cada una duplica lo que lootea). Se replica.</summary>
    public int doubleLootStacks = 0;
    /// <summary>Ataques obligatorios este turno (Conquest: cualquiera / Ambush: al mazo de monstruos). Se replica.</summary>
    public int mustAttackAny = 0;
    public int mustAttackDeck = 0;
    public int skipTurns = 0;            // Famine: turnos que se salta (el próximo que le toque)
    /// <summary>The Sun: turnos extra que jugará al terminar el actual.</summary>
    public int extraTurns = 0;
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
        if (extraSoulsOnCard == null) extraSoulsOnCard = new Dictionary<int, int>(); else extraSoulsOnCard.Clear();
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
    TheForgotten,
    WhoreOfBabylon,
    Guppy,
    DarkJudas,
    BumBo,
    Bethany,
    TheBaleful,
    JacobAndEsau,
    FlashIsaac,
    TheBenighted,
    TheDeceiver,
    TheDauntless,
    TheCurdled,
    TheCapricious,
    TheBroken,
    TheDeserter,
    TheHarlot,
    TheFettered,
    TheEnigma,
    TheEmpty,
    TheEnigmaFlipped,  // otro lado de The Enigma (Flip): no se puede elegir
    TheHoarder,        // Bag of Crafting
    TheZealot,         // Lemegeton
    TheSoiled,         // IBS
    TheSavage,         // Berserk
    TheMiser           // Keeper's Bargain
}
