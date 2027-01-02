#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(CardDataSO))]
public class CardDataSOEditor : Editor
{
    SerializedProperty cardIdProp;
    SerializedProperty cardNameProp;
    SerializedProperty cardTypeProp;
    SerializedProperty descriptionProp;
    SerializedProperty frontSpriteProp;
    SerializedProperty backSpriteProp;

    SerializedProperty healthProp;
    SerializedProperty diceReqProp;
    SerializedProperty attackProp;

    SerializedProperty rewardCoinsProp;
    SerializedProperty rewardLootProp;
    SerializedProperty rewardTreasureProp;
    SerializedProperty rewardSoulsMinProp;
    SerializedProperty rewardSoulsMaxProp;

    SerializedProperty effectsProp;

    SerializedProperty hasTriggerProp;
    SerializedProperty triggerRollProp;
    SerializedProperty triggerAtkDmgProp;
    SerializedProperty triggerHealProp;

    SerializedProperty isUniqueProp;
    SerializedProperty canPlayOtherTurnProp;
    SerializedProperty isSingleUseProp;
    SerializedProperty lootBecomesItemProp;
    SerializedProperty passiveTriggersProp;
    SerializedProperty isPassiveProp;
    SerializedProperty isEternalProp;

    // New
    SerializedProperty autoAssignBackProp;

    SerializedProperty lootConvertsToTreasureProp;
    SerializedProperty lootTreasureResultProp;

    SerializedProperty treasureDestroyableProp;

    SerializedProperty monsterRankProp;
    SerializedProperty bossSoulsProp;

    void OnEnable()
    {
        cardIdProp = serializedObject.FindProperty("cardId");
        cardNameProp = serializedObject.FindProperty("cardName");
        cardTypeProp = serializedObject.FindProperty("cardType");
        descriptionProp = serializedObject.FindProperty("description");
        frontSpriteProp = serializedObject.FindProperty("frontSprite");
        backSpriteProp = serializedObject.FindProperty("backSprite");

        healthProp = serializedObject.FindProperty("health");
        diceReqProp = serializedObject.FindProperty("diceRequirement");
        attackProp = serializedObject.FindProperty("attackDamage");

        rewardCoinsProp = serializedObject.FindProperty("rewardCoins");
        rewardLootProp = serializedObject.FindProperty("rewardLootCards");
        rewardTreasureProp = serializedObject.FindProperty("rewardTreasure");
        rewardSoulsMinProp = serializedObject.FindProperty("rewardSoulsMin");
        rewardSoulsMaxProp = serializedObject.FindProperty("rewardSoulsMax");

        effectsProp = serializedObject.FindProperty("effects");

        hasTriggerProp = serializedObject.FindProperty("hasCombatTrigger");
        triggerRollProp = serializedObject.FindProperty("combatTriggerRollValue");
        triggerAtkDmgProp = serializedObject.FindProperty("combatTriggerAttackerDamage");
        triggerHealProp = serializedObject.FindProperty("combatTriggerMonsterHeal");

        isUniqueProp = serializedObject.FindProperty("isUnique");
        canPlayOtherTurnProp = serializedObject.FindProperty("canPlayOnOtherTurn");
        isSingleUseProp = serializedObject.FindProperty("isSingleUse");
        lootBecomesItemProp = serializedObject.FindProperty("lootBecomesItem");
        passiveTriggersProp = serializedObject.FindProperty("passiveTriggers");
        isPassiveProp = serializedObject.FindProperty("isPassive");
        isEternalProp = serializedObject.FindProperty("isEternal");

        autoAssignBackProp = serializedObject.FindProperty("autoAssignBackSprite");

    lootConvertsToTreasureProp = serializedObject.FindProperty("lootConvertsToTreasure");
    lootTreasureResultProp = serializedObject.FindProperty("lootTreasureResult");

        treasureDestroyableProp = serializedObject.FindProperty("treasureDestroyable");

        monsterRankProp = serializedObject.FindProperty("monsterRank");
        bossSoulsProp = serializedObject.FindProperty("bossSouls");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        _drawn.Clear();

        EditorGUILayout.LabelField("Información Básica", EditorStyles.boldLabel);
        Field(cardIdProp);
        Field(cardNameProp);

        EditorGUI.BeginChangeCheck();
        Field(cardTypeProp);
        bool typeChanged = EditorGUI.EndChangeCheck();

    // Ocultar descripción: el sprite contiene el texto
    // Field(descriptionProp);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Sprites", EditorStyles.boldLabel);
        Field(frontSpriteProp);
        Field(backSpriteProp);
        Field(autoAssignBackProp);

        if (typeChanged && autoAssignBackProp.boolValue)
        {
            TryAutoAssignBackSprite();
        }

        // Conditional sections
        var type = (CardType)cardTypeProp.enumValueIndex;

        if (type == CardType.Loot)
        {
            DrawLootSection();
        }
        else if (type == CardType.Treasure)
        {
            DrawTreasureSection();
        }
        else if (type == CardType.Monster || type == CardType.Boss)
        {
            DrawMonsterSection();
        }
        else if (type == CardType.Bonus)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Alma global (Bonus Soul)", EditorStyles.boldLabel);
            Field(serializedObject.FindProperty("bonusSoulCondition"), new GUIContent("Meta"));
            Field(serializedObject.FindProperty("bonusSoulThreshold"), new GUIContent("Cantidad"));
            EditorGUILayout.HelpBox("Para entrar al sorteo, el asset debe estar en Resources/BonusSouls. Se eligen 3 al azar por partida.", MessageType.Info);
        }

        // Common properties
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Propiedades Especiales", EditorStyles.boldLabel);
        if (type == CardType.Loot)
        {
            // Para Loot permitimos marcar si es único (por defecto común)
            Field(isUniqueProp, new GUIContent("Único"));
        }
        else
        {
            // Para Tesoros/Monstruos/Habitaciones/Personajes queda forzado por validación
            using (new EditorGUI.DisabledScope(true))
            {
                Field(isUniqueProp, new GUIContent("Único (enforced)"));
            }
        }
        if (type == CardType.Treasure)
        {
            if (isPassiveProp.boolValue)
            {
                // Para tesoros pasivos, mostrar el flag editable (no aplica la regla de "activos en cualquier turno")
                Field(canPlayOtherTurnProp);
            }
            else
            {
                // Para objetos activos, el uso en turnos ajenos está habilitado por regla
                using (new EditorGUI.DisabledScope(true))
                {
                    Field(canPlayOtherTurnProp, new GUIContent("Puede usarse en otros turnos (regla)"));
                }
                EditorGUILayout.HelpBox("Los objetos ACTIVOS pueden usarse en turnos de cualquier jugador cuando están cargados.", MessageType.Info);
            }
        }
        else
        {
            Field(canPlayOtherTurnProp);
        }
        if (type == CardType.Loot)
        {
            using (new EditorGUI.DisabledScope(true))
            {
                Field(isSingleUseProp, new GUIContent("Uso único (enforced)"));
            }
        }
        if (type == CardType.Treasure)
        {
            Field(isPassiveProp, new GUIContent("Es Pasivo"));
            Field(isEternalProp, new GUIContent("Es Eterno"));
        }
        if (type != CardType.Treasure && type != CardType.Loot)
        {
            Field(isPassiveProp, new GUIContent("Es Pasivo"));
            Field(isEternalProp, new GUIContent("Es Eterno"));
        }

        // Effects list
        EditorGUILayout.Space();
        Field(effectsProp, true);

        // Todo campo que las secciones de arriba no dibujaron (habitaciones, campos nuevos...): nada queda oculto
        EditorGUILayout.Space();
        _showOthers = EditorGUILayout.Foldout(_showOthers, "Otros campos", true);
        if (_showOthers)
        {
            EditorGUI.indentLevel++;
            var it = serializedObject.GetIterator();
            bool enter = true;
            while (it.NextVisible(enter))
            {
                enter = false;
                if (it.name == "m_Script" || _drawn.Contains(it.name)) continue;
                EditorGUILayout.PropertyField(it, true);
            }
            EditorGUI.indentLevel--;
        }

        serializedObject.ApplyModifiedProperties();
    }

    // ---------------------------------------------------------------- Helpers
    readonly System.Collections.Generic.HashSet<string> _drawn = new System.Collections.Generic.HashSet<string>();
    static bool _showOthers;

    void Field(SerializedProperty p) { if (p == null) return; EditorGUILayout.PropertyField(p, true); _drawn.Add(p.name); }
    void Field(SerializedProperty p, bool children) { if (p == null) return; EditorGUILayout.PropertyField(p, children); _drawn.Add(p.name); }
    void Field(SerializedProperty p, GUIContent label) { if (p == null) return; EditorGUILayout.PropertyField(p, label, true); _drawn.Add(p.name); }
    void Field(string name, string label = null)
    {
        var p = serializedObject.FindProperty(name);
        if (p == null) return;
        if (label != null) Field(p, new GUIContent(label)); else Field(p);
    }

    void DrawLootSection()
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Loot", EditorStyles.boldLabel);
        using (new EditorGUI.DisabledScope(true))
        {
            Field(isSingleUseProp, new GUIContent("Uso único (enforced)"));
        }
        Field(lootConvertsToTreasureProp, new GUIContent("Trinket: Convierte a Tesoro"));
        if (lootConvertsToTreasureProp.boolValue)
        {
            Field(lootTreasureResultProp, new GUIContent("Tesoro Destino"));
        }
        Field(lootBecomesItemProp, new GUIContent("Trinket: se vuelve objeto"));
        if (lootBecomesItemProp.boolValue)
        {
            EditorGUILayout.HelpBox("Al resolverse se queda en el tablero como objeto pasivo (marca 'Es Pasivo'). Sus efectos van en 'Passive Triggers' y entran solos en la cadena.", MessageType.Info);
            Field(isPassiveProp, new GUIContent("Es Pasivo"));
            Field(passiveTriggersProp, true);
        }
        EditorGUILayout.HelpBox("Define el efecto con 'effects' para modularidad (CardEffects).", MessageType.Info);
    }

    void DrawTreasureSection()
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Treasure", EditorStyles.boldLabel);
        Field(isPassiveProp, new GUIContent("Es Pasivo"));
        Field(isEternalProp, new GUIContent("Es Eterno"));
        using (new EditorGUI.DisabledScope(isEternalProp.boolValue))
        {
            Field(treasureDestroyableProp, new GUIContent("Destruible"));
        }
        EditorGUILayout.HelpBox("Los objetos eternos no pueden destruirse ni aparecer en el mazo de Tesoros.", MessageType.Info);
        Field("isGuppy", "Objeto de Guppy");
        Field("extraLootPlays", "Jugadas de Loot extra en tu turno");
        Field("hiddenCurse", "Maldición oculta (calavera, indestructible)");
        Field("monsterDiceOnOwnerTurn", "+N al dado de los monstruos en tu turno");
        Field("coinsBecomeCounters", "Monedas → contadores (Bum-Bo!)");
        Field("attackBonusAtCounters", "+1 ataque con N+ contadores");
        Field("unlimitedAttacksAtCounters", "Ataques ilimitados con N+ contadores");
        Field("extraAttacksPerTurn", "Ataques extra en tu turno");
        Field("damageTakenBonus", "Daño recibido +N (Daddy Haunt)");
        Field("blocksCharacterRecharge", "El personaje no se recarga en tu paso de recarga (Mama Haunt)");
        Field("damageTakenSetTo", "Daño recibido se reduce a N (Dry Baby)");
        Field("attackBonusIfEmptyHand", "+N ataque con la mano vacía");
        Field("attackRollBonusIfBroke", "+N a tiradas de ataque con 0¢");
        Field("attackRollBonus", "+N a tus tiradas de ataque");
        Field("combatImmuneRollMin", "Monstruo: inmune a daño de combate desde tirada N");
        Field("combatImmuneRollMax", "Monstruo: inmune a daño de combate hasta tirada N");
        Field("othersDiceBonus", "Monstruo: +N al dado de los otros monstruos");
        Field("deathReturnDepth", "Monstruo: al morir vuelve al mazo como la carta N desde la cima");
        Field("attackGainOnDamage", "Monstruo: +N ataque hasta fin de turno al recibir daño");
        Field("attackGainOnAttackRoll", "Monstruo - Bony: con tiradas de ataque de este valor gana ataque hasta fin de turno");
        Field("attackGainOnAttackRollAmount", "Monstruo - Bony: cuánto ataque gana");
        Field("curseMustAttack", "Maldición - Curse of Blood Lust: debes atacar en tu turno si eres capaz");
        Field("rollAtOneHealth", "Monstruo - Globin: al llegar a 1 de vida, el activo tira (1-4 daño, 5-6 cura 2)");
        Field("rollWhenActiveDamages", "Monstruo - Dingle: cuando el activo le causa daño, el activo tira");
        Field("preventFirstDeathPerTurn", "Monstruo - Headless Horseman: la primera vez que fuera a morir cada turno, previene la muerte");
        Field("combatDamageHitsOtherMonsters", "Monstruo - Roundy: al causar daño de combate, N de daño a cada otro monstruo");
        Field("combatDamageRollSideHit", "Monstruo - Monstro II: al causar daño de combate, el activo tira (1-3 derecha, 4-6 izquierda)");
        Field("soulGainMostSoulsWins", "Monstruo - Mom's Heart!: quien gana esta alma elige al jugador con más almas; ese gana");
        Field("mustBeAttackedEachTurn", "Monstruo - Krampus: el activo debe atacarlo una vez cada turno si es capaz");
        Field("killLootWithOther", "Objeto - Book of Virtues: al matar a un monstruo, eliges a otro jugador y los dos lootean 1");
        Field("noDeathLootCoinPenalty", "Objeto - Soulbond: no pierdes ¢ ni descartas Loot al pagar la pena de muerte");
        Field("maxHealthPerCounter", "Objeto - Hypercoagulation: +N♥ por cada contador sobre esto (al final de tu turno, con 3+ los remueve y lootea 3)");
        Field("rechargeOnlyBySelf", "Objeto - Spindown Dice: solo se recarga con su propio efecto");
        Field("lootOnKill", "Objeto - Ceremonial Blade: cada vez que matas a un monstruo, lootea N");
        Field("glitchShopCopy", "Objeto - Glitch: al inicio y al final de tu turno gana las habilidades de un objeto de la tienda");
        Field("flipSideMonster", "Objeto - Anima Sola: monstruo del otro lado (al activarla se da vuelta y aparece como monstruo atacable)");
        Field("attackPerCounters", "Objeto - Abyss: +1 de ataque por cada N contadores sobre esto");
        Field("noCombatDamageOnRoll", "Objeto - Dead Weight: no recibes daño de combate con tiradas de ataque de N");
        Field("damageHitsNonActive", "Monstruo - Tumor: al recibir daño, N de daño a cada jugador no activo");
        Field("damageActiveChoosesHit", "Monstruo - Isaac!: al recibir daño, el activo elige un jugador vivo y le causa 1 de daño");
        Field("mirrorDamageSeat", "Monstruo: su daño también lo recibe el jugador a la izquierda (-1, anterior) / derecha (+1, siguiente) del activo");
        Field("lowHealthAttackBonus", "Monstruo: +N ataque mientras esté a 1 de vida");
        Field("combatDamageAllLoseCoins", "Monstruo: al causar daño de combate, cada jugador pierde N¢");
        Field("sixHitDamageLeft", "Monstruo: si recibe daño de combate con un 6, N de daño al jugador a la izquierda del activo");
        Field("missRollValue", "Monstruo: con tiradas de ataque de este valor, su daño de combate aumenta...");
        Field("missRollExtraDamage", "...en N (Horf: valor 2, +1)");
        Field("lowHealthDiceAt", "Monstruo - Larry Jr. / Mask of Infamy: mientras esté a N de vida o menos...");
        Field("lowHealthDiceBonus", "Monstruo - ...tiene +N al dado (Larry Jr.: 2 y +1; Mask of Infamy: 1 y +2)");
        Field("healOnCombatDamage", "Monstruo - Mega Fatty: cada vez que causa daño de combate, se cura N");
        Field("combatHitDamageAttacker", "Monstruo - Lust: cada vez que recibe daño de combate, N de daño al jugador atacante");
        Field("missRollDouble", "Monstruo - Leaper: su daño de combate es el doble con tiradas de ataque de este valor");
        Field("combatDamageOthersDamage", "Monstruo - The Bloat: cada vez que causa daño de combate, N de daño a cada jugador no activo");
        Field("damageAlsoLeftOfActive", "Monstruo - Rage Creep: el daño de combate que causa al jugador activo también se lo causa al de su izquierda");
        Field("combatDamageTargetLosesCoins", "Monstruo - Keeper Head: cada vez que causa daño de combate a un jugador, este pierde N¢");
        Field("combatDamageTargetDiscardsLoot", "Monstruo - Scolex: cada vez que causa daño de combate a un jugador, este descarta N cartas de Loot");
        Field("diceGainEveryOtherDamage", "Monstruo - The Haunt: cada segunda vez que recibe daño en el turno, +N al dado hasta el final del turno");
        Field("preventDamageRollMax", "Monstruo - The Duke of Flies: cada vez que fuera a recibir daño, el jugador activo tira; con 1..N se previene ese daño");
        Field("cannotBeAttacked", "Monstruo - Stoney: no puede ser atacado");
        Field("diesWhenOtherMonsterDies", "Monstruo - Stoney: cuando otro monstruo muera, esto muere");
        Field("combatHitNextAttackMod", "Monstruo - Parabite: cada vez que recibe daño de combate, el atacante tiene +N/-N a su próxima tirada de ataque este turno");
        Field("combatDamageNextAttackMod", "Monstruo - Round Worm: cada vez que causa daño de combate, el atacante tiene +N/-N a su próxima tirada de ataque este turno");
        Field("damagedNextAttackMod", "Monstruo - Polycephalus: cada vez que recibe daño, la próxima tirada de ataque del turno tiene +N/-N");
        Field("alsoHitOnRoll", "Monstruo - Knight: el atacante también le causa daño de combate con tiradas de ataque de N");
        Field("diceGainOnAttackRoll", "Monstruo - Imp: cada vez que el atacante saca N en una tirada de ataque, +1 al dado hasta el final del turno");
        Field("othersAttackBonus", "Monstruo - Death's Head: los otros monstruos tienen +N de ataque");
        Field("diceGainOnDamage", "Monstruo - Fistula: cada vez que recibe daño, +N al dado hasta el final del turno");
        Field("handSizeLimit", "Maldición - Curse of Tiny Hands: tu mano máxima es N (0 = normal)");
        Field("rechargeOnlyOne", "Maldición - Curse of Fatigue: no puedes recargar más de 1 objeto en tu paso de recarga");
        Field("doubleRewardOnAttackRoll", "Monstruo: recompensa doble si el último dado tirado (el que lo mata) es N");
        Field("extraLootStep", "Lootea +N en tu paso de looteo");
        Field("entersDeactivated", "Entra en juego desactivado");

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Activación", EditorStyles.boldLabel);
        Field("itemActivationType", "Tipo de activación");
        Field("activationCostType", "Costo (una sola habilidad)");
        Field("activationCostAmount", "Cantidad del costo");
        Field("rechargeAtEndOfOwnerTurn", "Recarga al final de tu turno");
        Field("abilities", "Habilidades");
        EditorGUILayout.HelpBox("Si 'Habilidades' tiene elementos, se usan ellas (cada una con su costo y efectos); si no, la activación de arriba con 'Effects'.", MessageType.Info);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Pasivos", EditorStyles.boldLabel);
        Field("passiveModifiers", "Modificadores pasivos");
        Field(passiveTriggersProp, new GUIContent("Disparadores (entran en la cadena)"));
        Field("counters", "Contadores iniciales");
        Field("preventsDamageWithCounters", "Previene daño gastando contadores");
    }

    void DrawMonsterSection()
    {
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Monster", EditorStyles.boldLabel);
        Field(healthProp);
        Field(diceReqProp);
        Field(attackProp);

        Field(rewardCoinsProp);
        Field(rewardLootProp);
        Field(rewardTreasureProp);
        Field(rewardSoulsMinProp);
        Field(rewardSoulsMaxProp);

        Field(monsterRankProp);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Especiales (eventos, maldiciones, efectos)", EditorStyles.boldLabel);
        Field("monsterKind", "Tipo (Normal / Evento / Maldición)");
        Field("monsterAura", "Maldito / Bendito");
        Field("onRevealEffects", "Evento: efectos al revelarse");
        Field("onDeathEffects", "Efectos al morir");
        Field(passiveTriggersProp, new GUIContent("Disparadores (globales / maldición)"));
        EditorGUILayout.HelpBox("Evento: se coloca, hace 'efectos al revelarse' y va al descarte. Maldición: se da a un jugador y sus disparadores actúan mientras la tenga. Normal: sus disparadores son efectos globales mientras esté en un espacio.", MessageType.Info);
        if ((MonsterRank)monsterRankProp.enumValueIndex == MonsterRank.Boss)
        {
            Field(bossSoulsProp, new GUIContent("Almas (Jefe)"));
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Trigger de Combate", EditorStyles.boldLabel);
        Field(hasTriggerProp);
        if (hasTriggerProp.boolValue)
        {
            Field(triggerRollProp);
            Field(triggerAtkDmgProp);
            Field(triggerHealProp);
        }
    }

    void TryAutoAssignBackSprite()
    {
        // Mapear por tipo a rutas por defecto en Resources (ajusta a tus carpetas)
        string path = null;
        var type = (CardType)cardTypeProp.enumValueIndex;
        switch (type)
        {
            case CardType.Loot: path = "Cards/Back/Loot/loot_back"; break;
            case CardType.Treasure: path = "Cards/Back/Treasure/treasure_back"; break;
            case CardType.Monster:
            case CardType.Boss: path = "Cards/Back/Monster/monster_back"; break;
            case CardType.Character: path = "Cards/Back/Character/character_back"; break;
            default: path = null; break;
        }

        if (!string.IsNullOrEmpty(path))
        {
            var spr = Resources.Load<Sprite>(path);
            if (spr != null)
            {
                backSpriteProp.objectReferenceValue = spr;
                serializedObject.ApplyModifiedProperties();
                Debug.Log($"[CardDataSOEditor] Dorso asignado automáticamente desde Resources: {path}");
            }
            else
            {
                Debug.LogWarning($"[CardDataSOEditor] No se encontró sprite de dorso en: Resources/{path}. Asigna manualmente o ajusta la ruta en el editor script.");
            }
        }
    }
}
#endif
