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
    [System.NonSerialized] public int roomHealthBonus; // Red Champions: +N♥ de la habitación ya sumado a 'health' (ver GameManager.ReconcileRoomMonsterHealth)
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
    // Mama Haunt: el personaje de su dueño no se recarga en su paso de recarga
    public bool blocksCharacterRecharge = false;
    // Empty Vessel: +N de ataque con la mano vacía / +N a las tiradas de ataque con 0¢
    public int attackBonusIfEmptyHand = 0;
    public int attackRollBonusIfBroke = 0;
    public int attackRollBonus = 0;          // Meat!: +N a tus tiradas de ataque (siempre)
    // Monstruo: no recibe daño de combate con tiradas de ataque entre min y max (Carrion Queen: 4-5). 0 = sin efecto
    public int combatImmuneRollMin = 0;
    public int combatImmuneRollMax = 0;
    public int othersDiceBonus = 0;      // Delirium: +N al dado de los OTROS monstruos
    public int deathReturnDepth = 0;     // Delirium: al morir vuelve al mazo de monstruos como la carta N desde la cima
    public int attackGainOnAttackRoll = 0;       // Bony: con tiradas de ataque de N, +attackGainOnAttackRollAmount de ataque hasta el final del turno
    public int attackGainOnAttackRollAmount = 0;
    public bool curseMustAttack = false;         // Curse of Blood Lust: debes atacar en tu turno si eres capaz
    public bool rollAtOneHealth = false;         // Globin: cada vez que llega a 1♥, el activo tira (1-4 recibe 1 de daño, 5-6 se cura en 2)
    public bool rollWhenActiveDamages = false;
    public bool preventFirstDeathPerTurn = false;  // Headless Horseman: la primera vez que fuera a morir cada turno, previene la muerte (+cura 2, +1 dado, -1 ataque)
    public bool damageActiveChoosesHit = false;
    public int combatDamageHitsOtherMonsters = 0;  // Roundy: cada vez que causa daño de combate, N de daño a cada otro monstruo
    public bool combatDamageRollSideHit = false;   // Monstro II: cada vez que causa daño de combate, el activo tira (1-3 derecha, 4-6 izquierda)
    public bool soulGainMostSoulsWins = false;     // Mom's Heart!: quien gana esta alma elige al jugador con más almas; ese gana
    public bool mustBeAttackedEachTurn = false;
    public int damageHitsNonActive = 0;
    public bool killLootWithOther = false;         // Book of Virtues: cada vez que matas a un monstruo, eliges a otro jugador y los dos lootean 1
    public bool noDeathLootCoinPenalty = false;    // Soulbond: no pierdes ¢ ni descartas Loot al pagar la pena de muerte
    public int maxHealthPerCounter = 0;            // Hypercoagulation: +N♥ por cada contador sobre esto
    public bool rechargeOnlyBySelf = false;        // Spindown Dice: solo se recarga por su propio efecto (no al inicio del turno ni con otros objetos)
    public int lootOnKill = 0;                     // Ceremonial Blade: cada vez que matas a un monstruo, lootea N
    [System.NonSerialized] public CardDataSO flipSideMonster; // Anima Sola: The Revenant
    public bool flipped = false;                   // Anima Sola: está del lado del monstruo (The Revenant en su espacio atacable)
    public bool silenced = false;                  // Dead Weight: sin habilidades (no se activa ni se dispara); monstruo: sus efectos se cancelan
    public int attackPerCounters = 0;              // Abyss: +1 de ataque por cada N contadores sobre esto
    public int noCombatDamageOnRoll = 0;           // Dead Weight: no recibes daño de combate con tiradas de ataque de N
    public bool glitchShopCopy = false;            // Glitch: al inicio y al final de tu turno gana las habilidades de un objeto de la tienda            // Tumor: cada vez que recibe daño, N de daño a cada jugador no activo    // Krampus: el jugador activo debe atacarlo una vez cada turno si es capaz    // Isaac!: cada vez que recibe daño, el activo elige un jugador vivo y esto le causa 1 de daño   // Dingle: cada vez que el activo le causa daño, el activo tira (1-2 recibe 1, 3-4 cada jugador 1, 5-6 Dingle 1)
    public int attackGainOnDamage = 0;   // Dark One: +N de ataque hasta el final del turno cada vez que recibe daño
    public int mirrorDamageSeat = 0;     // Evil Twin (-1: a la izquierda del activo = anterior) / Dople (+1: a la derecha = siguiente): el daño que recibe también lo recibe ese jugador
    public int lowHealthAttackBonus = 0;     // Gemini: +N de ataque mientras esté a 1 de vida
    public int combatDamageAllLoseCoins = 0; // Greed: cada vez que causa daño de combate, cada jugador pierde N¢
    public int sixHitDamageLeft = 0;         // Gluttony: si recibe daño de combate con un 6, N de daño al jugador a la izquierda del activo
    public int missRollValue = 0;            // Horf: con tiradas de ataque de este valor, su daño de combate aumenta en missRollExtraDamage
    public int missRollExtraDamage = 0;
    public int lowHealthDiceAt = 0; // Larry Jr. / Mask of Infamy: mientras esté a N de vida o menos...
    public int lowHealthDiceBonus = 0; // ...tiene +N al dado (Larry Jr.: 2 y +1; Mask of Infamy: 1 y +2)
    public int healOnCombatDamage = 0; // Mega Fatty: cada vez que causa daño de combate, se cura N
    public int combatHitDamageAttacker = 0; // Lust: cada vez que recibe daño de combate, N de daño al jugador atacante
    public int missRollDouble = 0; // Leaper: su daño de combate es el doble con tiradas de ataque de este valor
    public int combatDamageTargetLosesCoins = 0;
    public int combatDamageTargetDiscardsLoot = 0; // Scolex
    public int diceGainEveryOtherDamage = 0; // The Haunt: cada 2ª vez que recibe daño en el turno, +N al dado hasta el final del turno
    public int preventDamageRollMax = 0;     // The Duke of Flies: cada vez que fuera a recibir daño, el activo tira; con 1..N se previene
    public bool cannotBeAttacked = false;    // Stoney: no puede ser atacado
    public bool diesWhenOtherMonsterDies = false; // Stoney: cuando otro monstruo muera, esto muere
    public bool damageAlsoLeftOfActive = false; // Rage Creep: el daño de combate que causa al jugador activo también se lo causa al de su izquierda
    public int combatDamageOthersDamage = 0; // The Bloat: cada vez que causa daño de combate, N de daño a cada jugador no activo // Keeper Head: cada vez que causa daño de combate a un jugador, este pierde N¢
    public int combatHitNextAttackMod = 0; // Parabite: cada vez que recibe daño de combate, el atacante tiene +N/-N a su próxima tirada de ataque este turno
    public int combatDamageNextAttackMod = 0; // Round Worm: cada vez que causa daño de combate, el atacante tiene +N/-N a su próxima tirada de ataque este turno
    public int damagedNextAttackMod = 0; // Polycephalus: cada vez que recibe daño, la próxima tirada de ataque del turno tiene +N/-N
    public int alsoHitOnRoll = 0; // Knight: el atacante también le causa daño de combate con tiradas de ataque de N
    public int diceGainOnAttackRoll = 0; // Imp: cada vez que el atacante saca N en una tirada de ataque, +1 al dado hasta el final del turno
    public int othersAttackBonus = 0;   // Death's Head: los OTROS monstruos tienen +N de ataque
    public int diceGainOnDamage = 0;    // Fistula: cada vez que recibe daño, +N al dado hasta el final del turno
    public int handSizeLimit = 0;       // Curse of Tiny Hands: tu mano máxima es N (0 = normal)
    public bool rechargeOnlyOne = false; // Curse of Fatigue: no recargas más de 1 objeto en tu paso de recarga
    public int doubleRewardOnAttackRoll = 0; // Dinga: si el último dado tirado (el que lo mató) sacó N, su recompensa es el doble

    // Diplopia: mientras es copia de otro objeto pasivo, aquí se guarda su estado original (se restaura al final del turno)
    [System.NonSerialized] public CardData copyOriginal;
    [System.NonSerialized] public CardData copySource;
    [System.NonSerialized] public bool copyPermanent;
    [System.NonSerialized] public bool copyOneShot; // Placebo: vuelve a ser él mismo al usar la habilidad copiada // Modeling Clay: la copia no termina al final del turno
    public bool IsTemporaryCopy => copyOriginal != null && !copyPermanent;
    public bool IsClayCopy => copyOriginal != null && copyPermanent;
    public bool IsGlitchCopy => copyOriginal != null && !copyPermanent && copyOriginal.glitchShopCopy; // Glitch: copia completa temporal de un objeto de la tienda
    public bool IsGlitch => glitchShopCopy || (copyOriginal != null && copyOriginal.glitchShopCopy);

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
        to.blocksCharacterRecharge = from.blocksCharacterRecharge;
        to.damageTakenSetTo = from.damageTakenSetTo;
        to.attackBonusIfEmptyHand = from.attackBonusIfEmptyHand;
        to.attackRollBonusIfBroke = from.attackRollBonusIfBroke;
        to.attackRollBonus = from.attackRollBonus;
        to.combatImmuneRollMin = from.combatImmuneRollMin;
        to.combatImmuneRollMax = from.combatImmuneRollMax;
        to.othersDiceBonus = from.othersDiceBonus;
        to.deathReturnDepth = from.deathReturnDepth;
        to.attackGainOnDamage = from.attackGainOnDamage;
        to.attackGainOnAttackRoll = from.attackGainOnAttackRoll;
        to.attackGainOnAttackRollAmount = from.attackGainOnAttackRollAmount;
        to.curseMustAttack = from.curseMustAttack;
        to.rollAtOneHealth = from.rollAtOneHealth;
        to.rollWhenActiveDamages = from.rollWhenActiveDamages;
        to.preventFirstDeathPerTurn = from.preventFirstDeathPerTurn;
        to.damageActiveChoosesHit = from.damageActiveChoosesHit;
        to.combatDamageHitsOtherMonsters = from.combatDamageHitsOtherMonsters;
        to.combatDamageRollSideHit = from.combatDamageRollSideHit;
        to.soulGainMostSoulsWins = from.soulGainMostSoulsWins;
        to.mustBeAttackedEachTurn = from.mustBeAttackedEachTurn;
        to.damageHitsNonActive = from.damageHitsNonActive;
        to.killLootWithOther = from.killLootWithOther;
        to.noDeathLootCoinPenalty = from.noDeathLootCoinPenalty;
        to.maxHealthPerCounter = from.maxHealthPerCounter;
        to.rechargeOnlyBySelf = from.rechargeOnlyBySelf;
        to.lootOnKill = from.lootOnKill;
        to.glitchShopCopy = from.glitchShopCopy;
        to.flipSideMonster = from.flipSideMonster;
        to.attackPerCounters = from.attackPerCounters;
        to.noCombatDamageOnRoll = from.noCombatDamageOnRoll;
        to.mirrorDamageSeat = from.mirrorDamageSeat;
        to.doubleRewardOnAttackRoll = from.doubleRewardOnAttackRoll;
        to.combatHitNextAttackMod = from.combatHitNextAttackMod;
        to.combatDamageNextAttackMod = from.combatDamageNextAttackMod;
        to.damagedNextAttackMod = from.damagedNextAttackMod;
        to.alsoHitOnRoll = from.alsoHitOnRoll;
        to.diceGainOnAttackRoll = from.diceGainOnAttackRoll;
        to.othersAttackBonus = from.othersAttackBonus;
        to.diceGainOnDamage = from.diceGainOnDamage;
        to.handSizeLimit = from.handSizeLimit;
        to.rechargeOnlyOne = from.rechargeOnlyOne;
        to.lowHealthAttackBonus = from.lowHealthAttackBonus;
        to.combatDamageAllLoseCoins = from.combatDamageAllLoseCoins;
        to.sixHitDamageLeft = from.sixHitDamageLeft;
        to.missRollValue = from.missRollValue;
        to.missRollExtraDamage = from.missRollExtraDamage;
        to.lowHealthDiceAt = from.lowHealthDiceAt;
        to.lowHealthDiceBonus = from.lowHealthDiceBonus;
        to.healOnCombatDamage = from.healOnCombatDamage;
        to.combatHitDamageAttacker = from.combatHitDamageAttacker;
        to.missRollDouble = from.missRollDouble;
        to.combatDamageTargetLosesCoins = from.combatDamageTargetLosesCoins;
        to.combatDamageTargetDiscardsLoot = from.combatDamageTargetDiscardsLoot;
        to.diceGainEveryOtherDamage = from.diceGainEveryOtherDamage;
        to.preventDamageRollMax = from.preventDamageRollMax;
        to.cannotBeAttacked = from.cannotBeAttacked;
        to.diesWhenOtherMonsterDies = from.diesWhenOtherMonsterDies;
        to.damageAlsoLeftOfActive = from.damageAlsoLeftOfActive;
        to.combatDamageOthersDamage = from.combatDamageOthersDamage;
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
    // Battle Royale: evasión (dado) de los jugadores atacados (0 = 3, la versión original)
    public int roomAttackedEvasion = 0;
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
    GuppyItems,     // controlar N o más objetos de Guppy (Soul of Guppy)
    TreasureCounters, // cada vez que un jugador gana un tesoro: +1 contador; con N, el jugador activo la gana (Soul of Pride)
    KillCounters,     // cada vez que un jugador mata un monstruo: +1 contador (Soul of Lust)
    DeathCounters,    // cada vez que un jugador muere: +1 contador (Soul of Wrath)
    SoulsPickFewest,  // la primera vez que alguien controla N almas: el activo elige al que tiene menos almas (Soul of Envy)
    ItemsPickFewest   // la primera vez que alguien controla N objetos: el activo elige al que tiene menos objetos (Soul of Sloth)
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
    NoSoulGain = 4,      // All Hallows' Eve: los jugadores no pueden ganar almas
    MonstersAttackPlus1 = 5, // Black Champions: los monstruos tienen +1 de ataque
    MayCancelDeckAttack = 6, // Angelic Intervention: al atacar la cima del mazo, tras colocarlo, el activo puede cancelar el ataque
    ExtraLootStep = 7,       // Blessing of Gluttony: el activo lootea +1 en su paso de looteo
    EndTurnLose2Coins = 8,   // Bum-Bo Is Loose!: al final del turno, el activo pierde 2¢
    EndTurnDiscardLoot = 9,  // Butter Fingers: al final del turno, el activo descarta una carta de Loot
    DeathOthersGain4 = 10,   // Blood Money: cada vez que un jugador muera, cada otro jugador gana 4¢
    MustAttackBloodLust = 11,// Blood Lust: debe atacar cada turno; la 1ª vez que declara un ataque debe atacar una vez más
    MustAttackDeck = 12,     // Blind Rage: debe atacar el mazo de monstruos una vez cada turno
    PeekMonsterDeckOnAttack = 13, // Blessing of the Inner Eye: al declarar un ataque, puede mirar y ordenar las 3 primeras del mazo de monstruos
    ChallengeRoom = 14,      // Challenge Room: cada vez que un monstruo muera, el activo tira; 4-6: debe atacar una vez adicional
    ConjoinedTwin = 15,      // Conjoined Twin: cada vez que un monstruo muera, quien lo mató mata a otro jugador
    FloorSpikes = 16,        // Floor Spikes: cada vez que un jugador tire un 1, este recibe 1 de daño
    Equality = 17,           // Equality: si un jugador fuera a ganar ¢, en su lugar cada jugador gana esa cantidad
    GreedLooms = 18,         // Greed Looms: al final del turno, si el activo no compró, descarta su mano
    Gus = 19,                // Gus: la habitación puede ser atacada (ver GameManager.RoomsD)
    SamsonsBlessing = 20,    // Samson's Blessing: los jugadores tienen +1 de ataque
    MightForTheMeek = 21,    // Might for the Meek: los de menos almas tienen +1 de ataque y pueden atacar una vez adicional en su turno
    MaggysBlessing = 22,     // Maggy's Blessing: los jugadores tienen +1 de vida
    RedChampions = 23,       // Red Champions: los monstruos tienen +1 de vida
    RedVise = 24,            // Red Vise: al final del turno, si el activo tiene 1 o menos cartas de Loot, recibe 1 de daño
    PityForThePoor = 25,     // Pity for the Poor: los de menos almas pueden comprar un objeto de la tienda por 0¢ en su turno
    LaserEye = 26,           // Laser Eye!: cada vez que un jugador lootee, recibe 1 de daño
    IsaacsBlessing = 27,     // Isaac's Blessing: cada vez que un jugador fuera a tirar un 1 o un 6, puede re-tirarlo
    HeavyIsTheHead = 28,     // Heavy Is the Head: los de más objetos solo recargan un objeto en su paso de recarga
    Haunted = 29,            // Haunted!: cada vez que un jugador gane un alma, salta su próximo turno
    ShadowOfFamine = 30,     // Shadow of Famine: máximo una habilidad y una carta de Loot por jugador cada turno
    WhiteChampions = 31,     // White Champions: los monstruos tienen +1 al dado
    TaxForTheMighty = 32,    // Tax for the Mighty: el de más almas paga 2¢ a cada otro jugador para atacar
    StaticShock = 33,        // Static Shock: cada vez que un jugador active un objeto, recibe 1 de daño
    SplashDamage = 34,       // Splash Damage: cada vez que un jugador dañe a un monstruo, causa 1 de daño al de su izquierda
    SpoilsOfWar = 35,        // Spoils of War: cada vez que un jugador muera, cada otro jugador lootea 1
    SpiderWebs = 36,         // Spider Webs: al final del turno, el activo desactiva su personaje
    ShadowOfWar = 37,        // Shadow of War: al morir, antes de la pena de muerte, destruye un objeto no eterno
    SocialGoals = 38,        // Social Goals!: 5 metas comunes; no se descarta hasta completar 4; entonces cada jugador +2 tesoros (ver RoomsG)
}
