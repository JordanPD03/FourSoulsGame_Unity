using UnityEngine;
using System.Collections.Generic;
using UnityEngine.Serialization;

/// <summary>
/// ScriptableObject que define una carta de Four Souls.
/// Crea nuevas cartas desde: Assets > Create > Four Souls > Card
/// </summary>
[CreateAssetMenu(fileName = "New Card", menuName = "Four Souls/Card", order = 1)]
public class CardDataSO : ScriptableObject
{
    [Header("Información Básica")]
    [Tooltip("ID único de la carta")]
    public int cardId;
    
    [Tooltip("Nombre de la carta")]
    public string cardName = "New Card";
    
    [Tooltip("Tipo de carta")]
    public CardType cardType = CardType.Loot;
    
    [TextArea(3, 6)]
    [Tooltip("Descripción del efecto de la carta")]
    public string description = "";

    [Header("Sprites")]
    [Tooltip("Sprite de la cara frontal de la carta")]
    public Sprite frontSprite;
    
    [Tooltip("Sprite de la carta volteada (dorso). Si no se asigna, usa el dorso por defecto del mazo.")]
    public Sprite backSprite;

    [Header("Stats de Combate (solo monstruos)")]
    [Tooltip("Vida del monstruo")]
    public int health = 0;

    [Tooltip("Mínimo en el dado para poder dañarlo (ej: 3 = 3+)")]
    public int diceRequirement = 0;

    [FormerlySerializedAs("damage"), FormerlySerializedAs("atack")]
    [Tooltip("Daño de ataque del monstruo")]
    public int attackDamage = 0;

    [Header("Recompensas al derrotar (monstruos)")]
    [Tooltip("Monedas base que otorga al derrotarlo")]
    public int rewardCoins = 0;

    [Tooltip("Cartas de loot que roba el jugador al derrotarlo")]
    public int rewardLootCards = 0;

    [Tooltip("Tesoros que roba el jugador al derrotarlo")]
    public int rewardTreasure = 0;

    [Tooltip("Almas mínimas (opcional). Para valor fijo, deja Min=0 y usa Max como valor fijo")]
    public int rewardSoulsMin = 0;

    [Tooltip("Almas máximas. El sistema usa el mayor entre Min y Max como valor fijo de almas")]
    public int rewardSoulsMax = 0;

    [Header("Efectos")]
    [Tooltip("Lista de efectos que ejecuta esta carta")]
    public List<CardEffect> effects = new List<CardEffect>();
    
    [Header("Trigger de Combate (opcional, monstruos)")]
    [Tooltip("Si es verdadero, el monstruo reacciona a ciertos resultados del dado durante el combate")]
    public bool hasCombatTrigger = false;

    [Tooltip("Valor exacto del dado del atacante que activa el efecto (ej: 5)")]
    public int combatTriggerRollValue = 0;

    [Tooltip("Daño que recibe el atacante cuando se activa el trigger")]
    public int combatTriggerAttackerDamage = 0;

    [Tooltip("Curación que recibe el monstruo cuando se activa el trigger")]
    public int combatTriggerMonsterHeal = 0;
    
    [Header("Propiedades Especiales")]
    [Tooltip("Es una carta única (solo puede haber una en juego)")]
    public bool isUnique = false;
    
    [Tooltip("Puede ser jugada durante el turno de otro jugador")]
    public bool canPlayOnOtherTurn = false;
    
    [Tooltip("Se descarta inmediatamente después de usar")]
    public bool isSingleUse = true;

    [Tooltip("Trinket: al resolverse esta carta de Loot se queda en el tablero como objeto (no va al descarte)")]
    public bool lootBecomesItem = false;

    [Tooltip("Efectos pasivos del objeto que entran solos en la cadena cuando ocurre su evento (Trinkets)")]
    public List<PassiveTrigger> passiveTriggers = new List<PassiveTrigger>();
    
    [Tooltip("Es un objeto pasivo (permanece en juego)")]
    public bool isPassive = false;
    
    [Header("Persistencia del Objeto")]
    [Tooltip("Si es verdadero, el objeto es eterno y no puede perderse (objeto inicial del personaje)")]
    public bool isEternal = false;

    [Header("Auto-Asignación de Sprites")]
    [Tooltip("Si está activo, al cambiar el tipo de carta se intentará asignar automáticamente un sprite de dorso por defecto.")]
    public bool autoAssignBackSprite = true;

    [Header("Loot - Opciones")]
    [Tooltip("Si es un Trinket: al usarse se convierte en un Tesoro permanente")]
    public bool lootConvertsToTreasure = false;
    [Tooltip("Si 'Trinket', tesoro al que se convierte")]
    public CardDataSO lootTreasureResult;

    [Header("Treasure - Opciones")]
    [Tooltip("Este tesoro puede destruirse por penalización. Los objetos eternos no son destruibles.")]
    public bool treasureDestroyable = true;
    
    [Header("Item Activation (Treasures)")]
    [Tooltip("Tipo de activación del objeto: Pasivo (siempre activo), Activo (se tapea), o Activo de Paga (requiere costo)")]
    public ItemActivationType itemActivationType = ItemActivationType.Passive;
    
    [Tooltip("Tipo de costo para objetos de paga")]
    public ItemActivationCostType activationCostType = ItemActivationCostType.None;
    
    [Tooltip("Cantidad del costo (ej: 3 monedas, 1 loot a descartar)")]
    public int activationCostAmount = 0;
    
    [Tooltip("Modificadores pasivos que aplica este objeto (solo para Passive type)")]
    public List<PassiveModifier> passiveModifiers = new List<PassiveModifier>();

    [Tooltip("Si true, este objeto activo recarga al FINAL del turno de su propietario en vez de al inicio del siguiente (ej: Blood Lust)")]
    public bool rechargeAtEndOfOwnerTurn = false;

    [Tooltip("Contadores iniciales sobre este objeto (normalmente 0)")]
    public int counters = 0;

    [Tooltip("Loot que puede abrir una ventana de respuesta de quien lo tiene en mano (bomba, cancelar...). Las monedas no.")]
    public bool usableInResponse = false;

    [Tooltip("Lista de habilidades para objetos con VARIAS habilidades en una sola carta (ej: The Bone). Si está vacía, se usa el camino de una sola habilidad de arriba (itemActivationType/effects/activationCostType/activationCostAmount).")]
    public List<ItemAbility> abilities = new List<ItemAbility>();

    [Header("Habitación (solo cartas de tipo Room)")]
    [Tooltip("Efecto pasivo mientras la habitación está activa")]
    public RoomPassive roomPassive = RoomPassive.None;
    [Tooltip("Efectos al entrar en juego (se ejecutan en la cadena, con el jugador activo como dueño)")]
    public List<CardEffect> roomOnEnterEffects = new List<CardEffect>();
    [Tooltip("Efectos al inicio del turno de cada jugador")]
    public List<CardEffect> roomOnTurnStartEffects = new List<CardEffect>();
    [Tooltip("Al final del turno en que entró, se descarta y sale otra habitación")]
    public bool roomDiscardAtEndOfTurn = false;
    [Tooltip("No puede ser la primera habitación de la partida (sí puede salir después)")]
    public bool roomNotFirst = false;
    [Tooltip("Battle Royale: evasión de los jugadores atacados (0 = 3)")]
    public int roomAttackedEvasion = 0;

    [Header("Monster - Especiales (eventos, maldiciones, efectos al morir)")]
    [Tooltip("Normal = combate; Event = se resuelve al revelarse y va al descarte; Curse = se da a un jugador al revelarse (sus passiveTriggers actúan mientras la tenga)")]
    public MonsterKind monsterKind = MonsterKind.Normal;
    [Tooltip("Monstruo maldito (humo morado) o bendito (halo de luz)")]
    public MonsterAura monsterAura = MonsterAura.None;
    [Tooltip("Eventos: efectos al revelarse (jugador activo como dueño)")]
    public List<CardEffect> onRevealEffects = new List<CardEffect>();
    [Tooltip("Efectos al morir el monstruo (quien lo derrotó como dueño)")]
    public List<CardEffect> onDeathEffects = new List<CardEffect>();
    [Tooltip("Objeto de Guppy (Devil Deal busca uno en el mazo de Tesoros)")]
    public bool isGuppy = false;
    [Tooltip("Objeto: jugadas de Loot adicionales en tu turno (Belly Button)")]
    public int extraLootPlays = 0;
    [Tooltip("Objeto: maldición oculta (se muestra en la calavera, no es una maldición real y no se puede destruir). Baby Haunt")]
    public bool hiddenCurse = false;
    [Tooltip("Objeto: los monstruos tienen +N al dado en el turno de su dueño (Baby Haunt)")]
    public int monsterDiceOnOwnerTurn = 0;
    [Tooltip("Objeto: las monedas que fueras a ganar se vuelven contadores sobre esto (Bum-Bo!)")]
    public bool coinsBecomeCounters = false;
    [Tooltip("Objeto: +1 de ataque mientras tenga al menos N contadores (0 = no). Bum-Bo! nivel 10")]
    public int attackBonusAtCounters = 0;
    [Tooltip("Objeto: ataques ilimitados en tu turno mientras tenga al menos N contadores (0 = no). Bum-Bo! nivel 25")]
    public int unlimitedAttacksAtCounters = 0;
    [Tooltip("Objeto: ataques adicionales en tu turno (Champion Belt)")]
    public int extraAttacksPerTurn = 0;
    [Tooltip("Objeto: cada instancia de daño que recibe su dueño es +N (Daddy Haunt)")]
    public int damageTakenBonus = 0;
    [Tooltip("Objeto: el personaje de su dueño no se recarga en su paso de recarga (Mama Haunt)")]
    public bool blocksCharacterRecharge = false;
    [Tooltip("Objeto: cada instancia de daño que recibe su dueño se reduce a N (Dry Baby; 0 = no)")]
    public int damageTakenSetTo = 0;
    [Tooltip("Objeto: +N de ataque mientras su dueño no tenga cartas de Loot en la mano (Empty Vessel)")]
    public int attackBonusIfEmptyHand = 0;
    [Tooltip("Objeto: +N a las tiradas de ataque mientras su dueño tenga 0¢ (Empty Vessel)")]
    public int attackRollBonusIfBroke = 0;
    public int attackRollBonus = 0;
    public int extraLootStep = 0;
    [Tooltip("Monstruo: no recibe daño de combate con tiradas de ataque entre min y max (Carrion Queen: 4 y 5). 0 = sin efecto")]
    public int combatImmuneRollMin = 0;
    public int combatImmuneRollMax = 0;
    public int othersDiceBonus = 0;
    public int deathReturnDepth = 0;
    public int attackGainOnDamage = 0;
    public int attackGainOnAttackRoll = 0;
    public int attackGainOnAttackRollAmount = 0;
    public bool curseMustAttack = false;
    public bool rollAtOneHealth = false;
    public bool rollWhenActiveDamages = false;
    public bool preventFirstDeathPerTurn = false;
    public bool damageActiveChoosesHit = false;
    public int combatDamageHitsOtherMonsters = 0;
    public bool combatDamageRollSideHit = false;
    public bool soulGainMostSoulsWins = false;
    public bool mustBeAttackedEachTurn = false;
    public int damageHitsNonActive = 0;
    public bool killLootWithOther = false;
    public bool noDeathLootCoinPenalty = false;
    public int maxHealthPerCounter = 0;
    public bool rechargeOnlyBySelf = false;
    public int lootOnKill = 0;
    public bool glitchShopCopy = false;
    [Tooltip("Anima Sola: monstruo del otro lado de la carta (al activarla se da vuelta y aparece como monstruo atacable)")]
    public CardDataSO flipSideMonster;
    public int attackPerCounters = 0;        // Abyss: +1 de ataque por cada N contadores sobre esto
    public int noCombatDamageOnRoll = 0;     // Dead Weight: no recibes daño de combate con tiradas de ataque de N
    public int mirrorDamageSeat = 0;
    public int doubleRewardOnAttackRoll = 0;
    public int combatHitNextAttackMod = 0;
    public int combatDamageNextAttackMod = 0;
    public int damagedNextAttackMod = 0;
    public int alsoHitOnRoll = 0;
    public int diceGainOnAttackRoll = 0;
    public int othersAttackBonus = 0;
    public int diceGainOnDamage = 0;
    public int handSizeLimit = 0;
    public bool rechargeOnlyOne = false;
    public int lowHealthAttackBonus = 0;
    public int combatDamageAllLoseCoins = 0;
    public int sixHitDamageLeft = 0;
    public int missRollValue = 0;
    public int missRollExtraDamage = 0;
    public int lowHealthDiceAt = 0;
    public int lowHealthDiceBonus = 0;
    public int healOnCombatDamage = 0;
    public int combatHitDamageAttacker = 0;
    public int missRollDouble = 0;
    public int combatDamageTargetLosesCoins = 0;
    public int combatDamageTargetDiscardsLoot = 0;
    public int diceGainEveryOtherDamage = 0;
    public int preventDamageRollMax = 0;
    public bool cannotBeAttacked = false;
    public bool diesWhenOtherMonsterDies = false;
    public bool damageAlsoLeftOfActive = false;
    public int combatDamageOthersDamage = 0;
    public bool entersDeactivated = false;

    [Header("Alma global (Bonus Soul)")]
    [Tooltip("Meta para ganar esta alma global: el primer jugador que la cumpla la recibe (cuenta como 1 alma)")]
    public BonusSoulCondition bonusSoulCondition = BonusSoulCondition.None;
    [Tooltip("Cantidad de la meta (25 monedas, 10 cartas de Loot, 2 objetos de Guppy...)")]
    public int bonusSoulThreshold = 0;

    [Header("Objeto - Prevención con contadores")]
    [Tooltip("The Dead Cat: si fueras a recibir daño mientras tenga contadores, remueve esa cantidad de contadores y previene esa cantidad de daño")]
    public bool preventsDamageWithCounters = false;

    [Header("Monster - Opciones")]
    [Tooltip("Rango del enemigo (normal o jefe)")]
    public MonsterRank monsterRank = MonsterRank.Normal;
    [Tooltip("Almas fijas otorgadas por el jefe (además de otras recompensas)")]
    public int bossSouls = 0;

    /// <summary>
    /// Convierte este ScriptableObject a CardData para el sistema de juego
    /// </summary>
    public CardData ToCardData()
    {
        CardData data = new CardData(cardId, cardName, cardType, "");
        data.description = description;
    // Stats de monstruo
    data.health = health;
    data.diceRequirement = diceRequirement;
    data.attackDamage = attackDamage;

    // Recompensas
    data.rewardCoins = rewardCoins;
    data.rewardLootCards = rewardLootCards;
    data.rewardTreasure = rewardTreasure;
    data.rewardSoulsMin = rewardSoulsMin;
    data.rewardSoulsMax = rewardSoulsMax;
        data.isUnique = isUnique;
        data.canPlayOnOtherTurn = canPlayOnOtherTurn;
        data.isSingleUse = isSingleUse;
    data.isPassive = isPassive;
    data.isEternal = isEternal;
        data.frontSprite = frontSprite;
        data.backSprite = backSprite;
        data.sourceScriptableObject = this; // Mantener referencia al SO original
        
    // Item activation system
    data.itemActivationType = itemActivationType;
    data.costType = activationCostType;
    data.costAmount = activationCostAmount;
    data.rechargeAtEndOfOwnerTurn = rechargeAtEndOfOwnerTurn;
    data.counters = counters;
    data.usableInResponse = usableInResponse;

    // Habitación
    data.monsterKind = monsterKind;
    data.monsterAura = monsterAura;
    data.onRevealEffects = onRevealEffects != null ? new List<CardEffect>(onRevealEffects) : new List<CardEffect>();
    data.onDeathEffects = onDeathEffects != null ? new List<CardEffect>(onDeathEffects) : new List<CardEffect>();
    data.isGuppy = isGuppy;
    data.extraLootPlays = extraLootPlays;
    data.hiddenCurse = hiddenCurse;
    data.monsterDiceOnOwnerTurn = monsterDiceOnOwnerTurn;
    data.coinsBecomeCounters = coinsBecomeCounters;
    data.attackBonusAtCounters = attackBonusAtCounters;
    data.unlimitedAttacksAtCounters = unlimitedAttacksAtCounters;
    data.extraAttacksPerTurn = extraAttacksPerTurn;
    data.damageTakenBonus = damageTakenBonus;
    data.blocksCharacterRecharge = blocksCharacterRecharge;
    data.damageTakenSetTo = damageTakenSetTo;
    data.attackBonusIfEmptyHand = attackBonusIfEmptyHand;
    data.attackRollBonusIfBroke = attackRollBonusIfBroke;
    data.attackRollBonus = attackRollBonus;
    data.combatImmuneRollMin = combatImmuneRollMin;
    data.combatImmuneRollMax = combatImmuneRollMax;
    data.othersDiceBonus = othersDiceBonus;
    data.deathReturnDepth = deathReturnDepth;
    data.attackGainOnDamage = attackGainOnDamage;
    data.attackGainOnAttackRoll = attackGainOnAttackRoll;
    data.attackGainOnAttackRollAmount = attackGainOnAttackRollAmount;
    data.curseMustAttack = curseMustAttack;
    data.rollAtOneHealth = rollAtOneHealth;
    data.rollWhenActiveDamages = rollWhenActiveDamages;
    data.preventFirstDeathPerTurn = preventFirstDeathPerTurn;
    data.damageActiveChoosesHit = damageActiveChoosesHit;
    data.combatDamageHitsOtherMonsters = combatDamageHitsOtherMonsters;
    data.combatDamageRollSideHit = combatDamageRollSideHit;
    data.soulGainMostSoulsWins = soulGainMostSoulsWins;
    data.mustBeAttackedEachTurn = mustBeAttackedEachTurn;
    data.damageHitsNonActive = damageHitsNonActive;
    data.killLootWithOther = killLootWithOther;
    data.noDeathLootCoinPenalty = noDeathLootCoinPenalty;
    data.maxHealthPerCounter = maxHealthPerCounter;
    data.rechargeOnlyBySelf = rechargeOnlyBySelf;
    data.lootOnKill = lootOnKill;
    data.glitchShopCopy = glitchShopCopy;
    data.flipSideMonster = flipSideMonster;
    data.attackPerCounters = attackPerCounters;
    data.noCombatDamageOnRoll = noCombatDamageOnRoll;
    data.mirrorDamageSeat = mirrorDamageSeat;
    data.doubleRewardOnAttackRoll = doubleRewardOnAttackRoll;
    data.combatHitNextAttackMod = combatHitNextAttackMod;
    data.combatDamageNextAttackMod = combatDamageNextAttackMod;
    data.damagedNextAttackMod = damagedNextAttackMod;
    data.alsoHitOnRoll = alsoHitOnRoll;
    data.diceGainOnAttackRoll = diceGainOnAttackRoll;
    data.othersAttackBonus = othersAttackBonus;
    data.diceGainOnDamage = diceGainOnDamage;
    data.handSizeLimit = handSizeLimit;
    data.rechargeOnlyOne = rechargeOnlyOne;
    data.lowHealthAttackBonus = lowHealthAttackBonus;
    data.combatDamageAllLoseCoins = combatDamageAllLoseCoins;
    data.sixHitDamageLeft = sixHitDamageLeft;
    data.missRollValue = missRollValue;
    data.missRollExtraDamage = missRollExtraDamage;
    data.lowHealthDiceAt = lowHealthDiceAt;
    data.lowHealthDiceBonus = lowHealthDiceBonus;
    data.healOnCombatDamage = healOnCombatDamage;
    data.combatHitDamageAttacker = combatHitDamageAttacker;
    data.missRollDouble = missRollDouble;
    data.combatDamageTargetLosesCoins = combatDamageTargetLosesCoins;
    data.combatDamageTargetDiscardsLoot = combatDamageTargetDiscardsLoot;
    data.diceGainEveryOtherDamage = diceGainEveryOtherDamage;
    data.preventDamageRollMax = preventDamageRollMax;
    data.cannotBeAttacked = cannotBeAttacked;
    data.diesWhenOtherMonsterDies = diesWhenOtherMonsterDies;
    data.damageAlsoLeftOfActive = damageAlsoLeftOfActive;
    data.combatDamageOthersDamage = combatDamageOthersDamage;
    data.extraLootStep = extraLootStep;
    data.entersDeactivated = entersDeactivated;
    if (entersDeactivated) data.isReady = false;
    data.bonusSoulCondition = bonusSoulCondition;
    data.bonusSoulThreshold = bonusSoulThreshold;
    data.preventsDamageWithCounters = preventsDamageWithCounters;
    data.roomPassive = roomPassive;
    data.roomOnEnterEffects = roomOnEnterEffects != null ? new List<CardEffect>(roomOnEnterEffects) : new List<CardEffect>();
    data.roomOnTurnStartEffects = roomOnTurnStartEffects != null ? new List<CardEffect>(roomOnTurnStartEffects) : new List<CardEffect>();
    data.roomDiscardAtEndOfTurn = roomDiscardAtEndOfTurn;
    data.roomNotFirst = roomNotFirst;
    data.roomAttackedEvasion = roomAttackedEvasion;

    if (passiveTriggers != null && passiveTriggers.Count > 0)
    {
        data.passiveTriggers = new List<PassiveTrigger>(passiveTriggers);
    }
    if (lootBecomesItem) data.isSingleUse = false;

    // Copy passive modifiers
    if (passiveModifiers != null && passiveModifiers.Count > 0)
    {
        data.passiveModifiers = new List<PassiveModifier>(passiveModifiers);
    }

    // Copy multi-ability list (objetos con varias habilidades en una carta, ej: The Bone)
    if (abilities != null && abilities.Count > 0)
    {
        data.abilities = new List<ItemAbility>(abilities);
    }
        
    // Trigger de combate
    data.hasCombatTrigger = hasCombatTrigger;
    data.combatTriggerRollValue = combatTriggerRollValue;
    data.combatTriggerAttackerDamage = combatTriggerAttackerDamage;
    data.combatTriggerMonsterHeal = combatTriggerMonsterHeal;
        
        return data;
    }

    /// <summary>
    /// Ejecuta todos los efectos de esta carta
    /// </summary>
    public void ExecuteEffects(PlayerData player, GameManager gameManager, TargetSelection target = null)
    {
        if (effects == null || effects.Count == 0)
        {
            Debug.LogWarning($"[CardDataSO] {cardName} no tiene efectos para ejecutar");
            return;
        }

        CardData cardData = ToCardData();
        
        foreach (var effect in effects)
        {
            if (effect != null)
            {
                effect.Execute(player, cardData, gameManager, target);
            }
            else
            {
                Debug.LogWarning($"[CardDataSO] {cardName} tiene un efecto null en su lista");
            }
        }
    }

    /// <summary>
    /// Verifica si todos los efectos de la carta pueden ejecutarse
    /// </summary>
    public bool CanExecuteEffects(PlayerData player, GameManager gameManager)
    {
        if (effects == null || effects.Count == 0)
        {
            return true; // Sin efectos = siempre puede ejecutarse
        }

        CardData cardData = ToCardData();
        
        foreach (var effect in effects)
        {
            if (effect != null && !effect.CanExecute(player, cardData, gameManager))
            {
                return false;
            }
        }
        
        return true;
    }

    private void OnValidate()
    {
        // Enforcers solicitados
        switch (cardType)
        {
            case CardType.Loot:
                // Las cartas de Loot son de 1 solo uso, salvo los Trinkets
                isSingleUse = !lootBecomesItem; // los Trinkets (lootBecomesItem) no son de un solo uso
                // Algunas cartas de Loot pueden ser únicas, no forzamos false para permitir casos especiales
                break;
            case CardType.Treasure:
            case CardType.Monster:
            case CardType.Room:
            case CardType.Character:
                // Únicos por regla
                isUnique = true;
                break;
        }

        // Eterno siempre único
        if (isEternal)
        {
            isUnique = true;
            treasureDestroyable = false; // Los eternos no se destruyen
        }

        // Regla: Todos los objetos activos (Tesoro no pasivo) pueden usarse en turnos de cualquier jugador.
        // Enforzamos el flag por defecto para reflejar esta regla en datos.
        if (cardType == CardType.Treasure && !isPassive)
        {
            canPlayOnOtherTurn = true;
        }

        // Asegurar que el nombre del asset coincida con el nombre de la carta
        // (no en las copias "Pills! 2", "Dark Chest 2"..., que comparten nombre de carta; y nunca durante una importación:
        // Unity no deja renombrar ahí y llenaba la consola de errores al agregar archivos al proyecto)
        if (!string.IsNullOrEmpty(cardName) && name != cardName && !name.StartsWith(cardName) && name != "Chest Coins")
        {
            // Nota: esto solo funciona en el editor
            #if UNITY_EDITOR
            if (UnityEditor.AssetDatabase.IsAssetImportWorkerProcess()) return;
            var self = this;
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (self == null || self.name == self.cardName || string.IsNullOrEmpty(self.cardName)) return;
                string assetPath = UnityEditor.AssetDatabase.GetAssetPath(self);
                if (!string.IsNullOrEmpty(assetPath)) UnityEditor.AssetDatabase.RenameAsset(assetPath, self.cardName);
            };
            #endif
        }
    }
}

/// <summary>
/// Uso de cartas de loot
/// </summary>
public enum LootUsageType
{
    SingleUse,          // Se descarta al usar
    MultiUse,           // Puede usarse más de una vez
    ConvertsToTreasure  // Al usar, se convierte en un tesoro
}

/// <summary>
/// Plantillas típicas de efectos de loot (metadatos para guía de diseño)
/// </summary>
public enum LootPresetEffect
{
    None,
    GainCoins,          // lootAmount = monedas
    BombDamage,         // lootAmount = daño
    PeekTopOfDeck,      // lootTargetDeck, lootTopN
    RearrangeTopOfDeck, // lootTargetDeck, lootTopN
    PeekAndReturn       // lootTargetDeck, lootTopN
}

/// <summary>
/// Rango de monstruo
/// </summary>
public enum MonsterRank
{
    Normal,
    Boss
}
