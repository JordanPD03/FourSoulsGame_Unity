using UnityEngine;

/// <summary>
/// Datos de una carta individual (independiente de la vista)
/// Serializable para sincronización en red
/// </summary>
[System.Serializable]
public class CardData
{
    public int cardId;              // ID único para sincronización
    public string cardName;
    public CardType cardType;
    public string description;
    
    // Paths para cargar sprites desde Resources (legacy - usar frontSprite/backSprite cuando sea posible)
    public string frontSpritePath;
    public string backSpritePath;
    
    // Sprites directos (preferido sobre paths)
    public Sprite frontSprite;
    public Sprite backSprite;
    
    // Estado visual
    public bool isFaceUp = true;
    
    // Stats de combate (monstruos)
    public int health;              // Vida del monstruo
    public int diceRequirement;     // Requisito de dado (X+) para poder dañarlo
    public int attackDamage;        // Daño que realiza el monstruo
    public bool damageShield;       // Escudo de Yum Heart: previene la próxima instancia de daño este turno
    public int damageInstanceCap;   // The Hierophant: previene la próxima instancia de hasta N de daño este turno (monstruos)
    
    // Recompensas (monstruos)
    public int rewardCoins;         // Monedas base que otorga al derrotarlo
    public int rewardLootCards;     // Cartas de loot que roba el jugador
    public int rewardTreasure;      // Tesoros que roba el jugador
    public int rewardSoulsMin;      // Almas mínimas (p.e. bosses 1)
    public int rewardSoulsMax;      // Almas máximas (p.e. bosses 2)
    
    // Trigger de combate (opcional)
    public bool hasCombatTrigger;           // Si el monstruo reacciona a tiradas
    public int combatTriggerRollValue;      // Valor exacto que activa el trigger
    public int combatTriggerAttackerDamage; // Daño al atacante cuando se activa
    public int combatTriggerMonsterHeal;    // Curación del monstruo cuando se activa
    
    // Efectos (por ahora texto, luego será un sistema de efectos)
    public string effectDescription;
    
    // Propiedades especiales
    public bool isUnique = false;
    public bool canPlayOnOtherTurn = false;
    public bool isSingleUse = true;
    public bool isPassive = false;
    public bool isEternal = false; // Objetos eternos no pueden perderse (inicio de personaje)
    
    // === SISTEMA DE ACTIVACIÓN DE ITEMS (TESOROS) ===
    
    // Tipo de activación: Pasivo, Activo, o Activo de Paga
    public ItemActivationType itemActivationType = ItemActivationType.Passive;
    
    // Costo de activación (para PaidActive)
    public ItemActivationCostType costType = ItemActivationCostType.None;
    public int costAmount = 0; // Cantidad del costo (ej: 3 monedas, 1 loot)
    
    // Modificadores pasivos (para objetos Passive)
    public System.Collections.Generic.List<PassiveModifier> passiveModifiers = new System.Collections.Generic.List<PassiveModifier>();
    
    // Estado de uso para objetos activos (carga/recarga)
    // true = listo para usar (vertical); false = agotado/tapeado (horizontal) hasta la siguiente recarga del propietario
    public bool isReady = true;

    // Trinket (Loot que se vuelve objeto): efectos pasivos que entran solos en la cadena, y marca de "ya usado este turno" (X roja)
    public System.Collections.Generic.List<PassiveTrigger> passiveTriggers = new System.Collections.Generic.List<PassiveTrigger>();
    public bool triggerSpent = false;

    // === MONSTRUOS ESPECIALES (cardType == Monster) ===
    // Normal = combate; Event = se resuelve al revelarse y va al descarte; Curse = el jugador activo se la da a otro jugador al revelarse
    public MonsterKind monsterKind = MonsterKind.Normal;
    public MonsterAura monsterAura = MonsterAura.None;
    // Objetos (Tesoro): Belly Button (+N jugadas de Loot en tu turno), Baby Haunt (maldición oculta: va en la calavera, no se destruye; +N al dado de los monstruos en tu turno)
    public int extraLootPlays = 0;
    public bool hiddenCurse = false;
    public int monsterDiceOnOwnerTurn = 0;
    // Bum-Bo!: las monedas que fuera a ganar su dueño se vuelven contadores (niveles); con N+ contadores: +1 de ataque / ataques ilimitados
    public bool coinsBecomeCounters = false;
    public int attackBonusAtCounters = 0;
    public int unlimitedAttacksAtCounters = 0;
    // Champion Belt: ataques adicionales en el turno de su dueño
    public int extraAttacksPerTurn = 0;
    // Daño que recibe su dueño: Daddy Haunt (+N a cada instancia), Dry Baby (cada instancia se reduce a N; 0 = no)
    public int damageTakenBonus = 0;
    public int damageTakenSetTo = 0;
    // Empty Vessel: +N de ataque con la mano vacía / +N a las tiradas de ataque con 0¢
    public int attackBonusIfEmptyHand = 0;
    public int attackRollBonusIfBroke = 0;
    public int attackRollBonus = 0;          // Meat!: +N a tus tiradas de ataque (siempre)

    // Diplopia: mientras es copia de otro objeto pasivo, aquí se guarda su estado original (se restaura al final del turno)
    [System.NonSerialized] public CardData copyOriginal;
    [System.NonSerialized] public CardData copySource;
    [System.NonSerialized] public bool copyPermanent;
    [System.NonSerialized] public bool copyOneShot; // Placebo: vuelve a ser él mismo al usar la habilidad copiada // Modeling Clay: la copia no termina al final del turno
    public bool IsTemporaryCopy => copyOriginal != null && !copyPermanent;
    public bool IsClayCopy => copyOriginal != null && copyPermanent;

    public int extraLootStep = 0;            // Mom's Purse / Mom's Coin Purse: lootea +N durante tu paso de looteo
    public bool entersDeactivated = false;   // Mom's Shovel: entra en juego desactivado
    [System.NonSerialized] public bool damageReduceTo1; // Mom's Bra (monstruos): la próxima instancia de daño se reduce a 1

    /// <summary>Modeling Clay: pasa a ser una copia completa (activa o pasiva) de 'src', para siempre, conservando su identidad.</summary>
    public void BecomeFullCopyOf(CardData src)
    {
        if (src == null || src == this) return;
        if (copyOriginal == null) copyOriginal = (CardData)MemberwiseClone();
        copyPermanent = true;
        copySource = src;
        CopyItemBehaviour(src, this);
        cardName = $"{copyOriginal.cardName} ({src.cardName})";
        isPassive = src.isPassive;
        itemActivationType = src.itemActivationType;
        abilities = src.abilities != null ? new System.Collections.Generic.List<ItemAbility>(src.abilities) : new System.Collections.Generic.List<ItemAbility>();
        costType = src.costType;
        costAmount = src.costAmount;
        usableInResponse = src.usableInResponse;
        canPlayOnOtherTurn = src.canPlayOnOtherTurn;
        rechargeAtEndOfOwnerTurn = src.rechargeAtEndOfOwnerTurn;
        effectDescription = src.effectDescription;
        sourceScriptableObject = src.sourceScriptableObject; // sus efectos al activarse
    }

    /// <summary>Diplopia: pasa a ser una copia (pasiva) de 'src' conservando su identidad (cardId, dueño, contadores).</summary>
    public void BecomeCopyOf(CardData src)
    {
        if (src == null || src == this) return;
        if (copyOriginal == null) copyOriginal = (CardData)MemberwiseClone();
        copySource = src;
        CopyItemBehaviour(src, this);
        cardName = $"{copyOriginal.cardName} ({src.cardName})";
        isPassive = true;
        itemActivationType = ItemActivationType.Passive;
        abilities = new System.Collections.Generic.List<ItemAbility>();
    }

    /// <summary>Diplopia: vuelve a ser ella misma.</summary>
    public void RevertCopy()
    {
        var o = copyOriginal;
        if (o == null) return;
        CopyItemBehaviour(o, this);
        cardName = o.cardName;
        isPassive = o.isPassive;
        itemActivationType = o.itemActivationType;
        abilities = o.abilities;
        costType = o.costType;
        costAmount = o.costAmount;
        usableInResponse = o.usableInResponse;
        canPlayOnOtherTurn = o.canPlayOnOtherTurn;
        rechargeAtEndOfOwnerTurn = o.rechargeAtEndOfOwnerTurn;
        effectDescription = o.effectDescription;
        sourceScriptableObject = o.sourceScriptableObject;
        copyOriginal = null;
        copySource = null;
        copyPermanent = false;
        copyOneShot = false;
    }

    private static void CopyItemBehaviour(CardData from, CardData to)
    {
        to.frontSprite = from.frontSprite;
        to.frontSpritePath = from.frontSpritePath;
        to.description = from.description;
        to.passiveModifiers = from.passiveModifiers != null ? new System.Collections.Generic.List<PassiveModifier>(from.passiveModifiers) : new System.Collections.Generic.List<PassiveModifier>();
        to.passiveTriggers = from.passiveTriggers != null ? new System.Collections.Generic.List<PassiveTrigger>(from.passiveTriggers) : new System.Collections.Generic.List<PassiveTrigger>();
        to.extraLootPlays = from.extraLootPlays;
        to.monsterDiceOnOwnerTurn = from.monsterDiceOnOwnerTurn;
        to.coinsBecomeCounters = from.coinsBecomeCounters;
        to.attackBonusAtCounters = from.attackBonusAtCounters;
        to.unlimitedAttacksAtCounters = from.unlimitedAttacksAtCounters;
        to.extraAttacksPerTurn = from.extraAttacksPerTurn;
        to.preventsDamageWithCounters = from.preventsDamageWithCounters;
        to.damageTakenBonus = from.damageTakenBonus;
        to.damageTakenSetTo = from.damageTakenSetTo;
        to.attackBonusIfEmptyHand = from.attackBonusIfEmptyHand;
        to.attackRollBonusIfBroke = from.attackRollBonusIfBroke;
        to.attackRollBonus = from.attackRollBonus;
        to.extraLootStep = from.extraLootStep;
        to.isGuppy = from.isGuppy;
    }

    /// <summary>¿Se muestra su contador (en el tablero y en la carta)? Solo si tiene alguno (The Dead Cat: siempre).</summary>
    public bool ShowsCounterBadge => counters > 0 || preventsDamageWithCounters;
    // Eventos: efectos que se ejecutan (con el jugador activo como dueño) al revelarse
    public System.Collections.Generic.List<CardEffect> onRevealEffects = new System.Collections.Generic.List<CardEffect>();
    // Monstruos: efectos que se ejecutan (con quien lo derrotó como dueño) al morir
    public System.Collections.Generic.List<CardEffect> onDeathEffects = new System.Collections.Generic.List<CardEffect>();
    // Objeto de Guppy (Devil Deal busca uno en el mazo de Tesoros)
    public bool isGuppy = false;
    // Alma global: meta para ganarla (ver BonusSoulCondition)
    public BonusSoulCondition bonusSoulCondition = BonusSoulCondition.None;
    public int bonusSoulThreshold = 0;
    /// <summary>The Dead Cat: si fueras a recibir daño con contadores sobre él, remueve esa cantidad y previene ese daño.</summary>
    public bool preventsDamageWithCounters = false;

    // Si true, este objeto activo recarga al FINAL del turno de su propietario (en vez del
    // default: inicio del siguiente turno del propietario). Ej: Blood Lust.
    public bool rechargeAtEndOfOwnerTurn = false;

    // Contadores acumulados sobre este objeto (ej: The Bone). Sin relación con isReady — un
    // objeto puede tener contadores Y estar tapeado/destapado independientemente.
    public int counters = 0;

    // Carta de Loot que vale la pena jugar EN RESPUESTA a algo de la cadena (bomba, cartas de
    // cancelar...). Solo decide si la carta puede ABRIR la ventana de respuesta de un jugador que
    // la tiene en mano (las monedas no — si no, cada carta jugada esperaría); una vez abierta la
    // ventana se puede jugar cualquier Loot.
    public bool usableInResponse = false;

    // Lista de habilidades para objetos con VARIAS habilidades en la misma carta (ej: The
    // Bone). Si está vacía, el objeto usa el camino de una sola habilidad de siempre
    // (itemActivationType/effects/costType/costAmount arriba) — Blood Lust y Lazarus' Rags
    // siguen así, sin tocar nada de lo que ya funciona.
    public System.Collections.Generic.List<ItemAbility> abilities = new System.Collections.Generic.List<ItemAbility>();


    // === HABITACIONES (solo cardType == Room) ===
    // Efecto pasivo que afecta a toda la mesa mientras la habitación está activa.
    public RoomPassive roomPassive = RoomPassive.None;
    // Se ejecuta (en la cadena) cuando la habitación entra en juego.
    public System.Collections.Generic.List<CardEffect> roomOnEnterEffects = new System.Collections.Generic.List<CardEffect>();
    // Se ejecuta al inicio del turno de cada jugador mientras la habitación está activa.
    public System.Collections.Generic.List<CardEffect> roomOnTurnStartEffects = new System.Collections.Generic.List<CardEffect>();
    // Si true, al final del turno en que entró la habitación se descarta y sale otra.
    public bool roomDiscardAtEndOfTurn = false;
    // Si true, no puede ser la primera habitación de la partida (sí puede salir después)
    public bool roomNotFirst = false;
    // Referencia al ScriptableObject original (para ejecutar efectos)
    [System.NonSerialized]
    public CardDataSO sourceScriptableObject;
    
    public CardData(int id, string name, CardType type, string spritePath)
    {
        cardId = id;
        cardName = name;
        cardType = type;
        frontSpritePath = spritePath;
    }
}

/// <summary>
/// Tipos de cartas en Four Souls
/// </summary>
public enum MonsterKind { Normal = 0, Event = 1, Curse = 2 }

/// <summary>Categoría de monstruo: maldito (humo morado) o bendito (halo de luz).</summary>
public enum MonsterAura { None = 0, Cursed = 1, Holy = 2 }

/// <summary>Meta de un alma global (Bonus Soul): el primer jugador que la cumpla gana esa alma.</summary>
public enum BonusSoulCondition
{
    None,
    Coins,          // tener N¢ o más (Soul of Greed)
    LootInHand,     // tener N o más cartas de Loot en la mano (Soul of Gluttony)
    GuppyItems      // controlar N o más objetos de Guppy (Soul of Guppy)
}

public enum CardType
{
    Loot,           // Cartas de botín (úsalas en tu turno)
    Treasure,       // Tesoros (permanentes o activables)
    Monster,        // Monstruos normales
    Boss,           // Monstruos jefes
    Room,           // Cartas de habitación (bonus rooms)
    Character,      // Carta de personaje
    Soul,           // Almas (condición de victoria)
    Curse,          // Maldiciones
    Bonus           // Bonificaciones
}

/// <summary>Efectos pasivos de una habitación (afectan a todos los jugadores mientras está activa).</summary>
public enum RoomPassive
{
    None = 0,
    DoubleRewards = 1,   // Blessing of the Sack: las recompensas de monstruos se duplican
    ShopDiscount5 = 2,   // Blessing of Steam: lo que compra el jugador activo cuesta 5¢ menos
    AttackPlayers = 3,   // Battle Royale: el activo puede atacar jugadores (ver GameManager.Pvp.cs)
}
