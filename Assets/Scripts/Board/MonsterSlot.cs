using UnityEngine;
using TMPro;
using DG.Tweening;
using System.Collections.Generic;

/// <summary>
/// Representa un slot individual donde se coloca un monstruo en el tablero.
/// Maneja la visualización y el estado del monstruo.
/// </summary>
public class MonsterSlot : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Objeto visual de la carta de monstruo base (se instancia dinámicamente)")]
    private GameObject monsterCardObject;
    
    [Tooltip("Datos del monstruo base en este slot")]
    private CardData currentMonster;

    // Sistema de pila de overlays (monstruos colocados encima del existente)
    private class OverlayCard
    {
        public CardData data;
        public GameObject gameObject;
    }
    private List<OverlayCard> overlayStack = new List<OverlayCard>();

    /// <summary>
    /// Propiedad pública para acceder a los datos del monstruo actual (el de hasta arriba)
    /// </summary>
    /// <summary>Espacio de una habitación que puede ser atacada (Gus): no se le meten ni se le sacan monstruos, salvo al morir.</summary>
    public bool IsRoomSlot { get; set; }
    /// <summary>Anima Sola: espacio de un monstruo que es la otra cara de un objeto (The Revenant). Se ataca como Gus.</summary>
    public bool IsItemSlot { get; set; }
    public PlayerData ItemOwner { get; set; }
    public CardData ItemCard { get; set; }
    /// <summary>Espacio especial (habitación atacable o lado monstruo de un objeto): no es un espacio normal de monstruos.</summary>
    public bool IsSpecialSlot => IsRoomSlot || IsItemSlot;

    public CardData CurrentMonster
    {
        get
        {
            // El monstruo activo es el último overlay de la pila, o el base si no hay overlays
            if (overlayStack.Count > 0)
                return overlayStack[overlayStack.Count - 1].data;
            return currentMonster;
        }
    }

    [Header("Text Displays")]
    [Tooltip("Texto que muestra la vida del monstruo (HP)")]
    [SerializeField] private TMP_Text healthText;
    
    [Tooltip("Texto del requisito de dado para dañar al monstruo")]
    [SerializeField] private TMP_Text diceText;
    
    [Tooltip("Texto que muestra el ataque del monstruo (ATK)")]
    [SerializeField] private TMP_Text attackText;

    [Header("Auto-bind Hints (optional)")]
    [Tooltip("Nombre o parte del nombre del objeto de texto de HP (ej: 'HPText')")] 
    [SerializeField] private string healthTextNameHint;
    [Tooltip("Nombre o parte del nombre del objeto de texto de Dado (ej: 'DiceText' o 'Req')")] 
    [SerializeField] private string diceTextNameHint;
    [Tooltip("Nombre o parte del nombre del objeto de texto de ATK (ej: 'ATKText' o 'Damage')")] 
    [SerializeField] private string attackTextNameHint;

    [Header("Visual Feedback")]
    [Tooltip("Transform donde se posiciona la carta")]
    [SerializeField] private Transform cardAnchor;
    
    [Tooltip("Escala local de la carta de monstruo (ej: 0.3 para reducir tamaño)")]
    [SerializeField] private float cardScale = 0.3f;

    [Header("Animation Settings")]
    [Tooltip("Duración de la animación de entrada")]
    #pragma warning disable CS0414 // guardado en escena/prefab, ya no se usa
    [SerializeField] private float spawnAnimationDuration = 0.5f;
    #pragma warning restore CS0414
    
    [Tooltip("Altura desde donde cae la carta")]
    #pragma warning disable CS0414 // guardado en escena/prefab, ya no se usa
    [SerializeField] private float spawnDropHeight = 2f;
    #pragma warning restore CS0414

    // Highlight de combate
    private bool combatHighlighted = false;
    private Color originalSpriteColor = Color.white;

    private void Awake()
    {
        if (cardAnchor == null)
        {
            cardAnchor = transform;
        }

        // Intentar auto-vincular textos si no están asignados en el inspector
        EnsureStatTextsBound();

        // Humo morado (maldito) / halo (bendito) sobre la carta del monstruo
        var aura = GetComponent<MonsterAuraFx>();
        if (aura == null) aura = gameObject.AddComponent<MonsterAuraFx>();
        aura.slot = this;
    }

    /// <summary>
    /// Asigna un monstruo a este slot
    /// </summary>
    public void SetMonster(CardData monsterData, GameObject cardObject)
    {
        // Limpiar monstruo anterior si existe
        ClearMonster();

        currentMonster = monsterData;
        monsterCardObject = cardObject;

        // Asegurar que los textos estén vinculados
        EnsureStatTextsBound();

        // Posicionar la carta en el anchor
        if (cardObject != null && cardAnchor != null)
        {
            cardObject.transform.SetParent(cardAnchor);
            cardObject.transform.localPosition = Vector3.zero;
            cardObject.transform.localScale = Vector3.one * cardScale;
            
            // Asegurar que la carta se renderiza por encima del slot
            var cardSR = cardObject.GetComponent<SpriteRenderer>();
            if (cardSR == null) cardSR = cardObject.GetComponentInChildren<SpriteRenderer>();
            if (cardSR != null)
            {
                cardSR.sortingOrder = 10; // Mayor que el MonsterSlot (asume que el slot usa 0)
            }
            
            // Animar entrada
            PlaySpawnAnimation();
        }

        // Actualizar WorldTargetable si existe
        var worldTargetable = GetComponent<WorldTargetable>();
        if (worldTargetable != null)
        {
            worldTargetable.targetType = TargetType.Monster;
            worldTargetable.monsterCardUI = monsterData;
        }
        // Configurar WorldTargetable en el objeto de la carta
        if (monsterCardObject != null)
        {
            var cardWT = monsterCardObject.GetComponent<WorldTargetable>();
            bool wasJustAdded = false;
            
            if (cardWT == null)
            {
                // Debug.Log($"[MonsterSlot] Añadiendo WorldTargetable a {monsterCardObject.name}");
                cardWT = monsterCardObject.AddComponent<WorldTargetable>();
                wasJustAdded = true;
            }
            
            if (cardWT != null)
            {
                cardWT.targetType = TargetType.Monster;
                cardWT.monsterCardUI = monsterData;
                // Asegurar que esté habilitado (importante si se reutiliza el objeto)
                cardWT.enabled = true;
                
                // Si acabamos de añadir el componente, inicializarlo manualmente
                if (wasJustAdded)
                {
                    // Añadir BoxCollider2D si no existe
                    var col = monsterCardObject.GetComponent<BoxCollider2D>();
                    if (col == null)
                    {
                        col = monsterCardObject.AddComponent<BoxCollider2D>();
                        // Debug.Log($"[MonsterSlot] BoxCollider2D añadido a {monsterCardObject.name}");
                    }
                    
                    // Ajustar collider al sprite
                    var sr = monsterCardObject.GetComponent<SpriteRenderer>();
                    if (sr == null) sr = monsterCardObject.GetComponentInChildren<SpriteRenderer>();
                    
                    if (sr != null && col != null)
                    {
                        var bounds = sr.bounds;
                        var sizeWorld = bounds.size;
                        var centerWorld = bounds.center;
                        
                        Vector3 lossy = monsterCardObject.transform.lossyScale;
                        float sx = Mathf.Approximately(lossy.x, 0f) ? 1f : lossy.x;
                        float sy = Mathf.Approximately(lossy.y, 0f) ? 1f : lossy.y;
                        Vector2 sizeLocal = new Vector2(sizeWorld.x / sx, sizeWorld.y / sy);
                        Vector2 centerLocal = monsterCardObject.transform.InverseTransformPoint(centerWorld);
                        
                        col.size = sizeLocal;
                        col.offset = centerLocal;
                        
                        // Debug.Log($"[MonsterSlot] Collider ajustado: size={col.size}, offset={col.offset}");
                    }
                    else if (sr == null)
                    {
                        Debug.LogWarning($"[MonsterSlot] No se encontró SpriteRenderer en {monsterCardObject.name}!");
                    }
                }
                else
                {
                    // Si ya existía el componente, asegurar que el collider también esté habilitado
                    var col = monsterCardObject.GetComponent<BoxCollider2D>();
                    if (col != null)
                    {
                        col.enabled = true;
                    }
                }
                
                // Debug.Log($"[MonsterSlot] WorldTargetable configurado: targetType={cardWT.targetType}, hasCollider={monsterCardObject.GetComponent<BoxCollider2D>() != null}");
            }
            else
            {
                Debug.LogError($"[MonsterSlot] No se pudo añadir WorldTargetable a {monsterCardObject.name}");
            }
        }

        // Actualizar displays
        UpdateHealthDisplay();
        UpdateDiceDisplay();
        UpdateAttackDisplay();

    // Debug.Log($"[MonsterSlot] Monstruo '{monsterData.cardName}' asignado (HP: {monsterData.health}, ATK: {monsterData.attackDamage})");
    }

    /// <summary>
    /// Coloca un monstruo en forma de overlay (encima del existente). El overlay pasa a ser el monstruo activo.
    /// </summary>
    public void SetMonsterOverlay(CardData monsterData, GameObject cardObject)
    {
        // Crear nuevo overlay
        var newOverlay = new OverlayCard
        {
            data = monsterData,
            gameObject = cardObject
        };
        
        // El monstruo anterior (sea base o último overlay) se oculta cuando el nuevo termina de llegar y darse vuelta encima
        var previousTop = GetTopCardObject();
        if (cardObject == null || cardAnchor == null) HideCardVisually(previousTop); // sin animación: se oculta ya, como antes
        
        // Añadir a la pila
        overlayStack.Add(newOverlay);

        if (cardObject != null && cardAnchor != null)
        {
            cardObject.transform.SetParent(cardAnchor);
            // Offset vertical según la posición en la pila para efecto visual
            float stackOffset = overlayStack.Count * 0.02f;
            cardObject.transform.localPosition = Vector3.zero + Vector3.up * stackOffset;
            cardObject.transform.localScale = Vector3.one * cardScale;

            var sr = cardObject.GetComponent<SpriteRenderer>();
            if (sr == null) sr = cardObject.GetComponentInChildren<SpriteRenderer>();
            if (sr != null)
            {
                // Sorting order más alto para cada nivel de la pila
                sr.sortingOrder = 20 + overlayStack.Count;
            }

            // Asegurar WorldTargetable en overlay para interacciones
            var cardWT = cardObject.GetComponent<WorldTargetable>();
            if (cardWT == null)
            {
                cardWT = cardObject.AddComponent<WorldTargetable>();
            }
            
            if (cardWT != null)
            {
                cardWT.targetType = TargetType.Monster;
                cardWT.monsterCardUI = monsterData;
                cardWT.enabled = true;
                
                // Configurar collider
                var col = cardObject.GetComponent<BoxCollider2D>();
                if (col == null)
                {
                    col = cardObject.AddComponent<BoxCollider2D>();
                }
                
                if (col != null)
                {
                    col.enabled = true;
                    
                    // Ajustar collider al sprite del overlay
                    if (sr != null)
                    {
                        var bounds = sr.bounds;
                        var sizeWorld = bounds.size;
                        var centerWorld = bounds.center;
                        
                        Vector3 lossy = cardObject.transform.lossyScale;
                        float sx = Mathf.Approximately(lossy.x, 0f) ? 1f : Mathf.Abs(lossy.x);
                        float sy = Mathf.Approximately(lossy.y, 0f) ? 1f : Mathf.Abs(lossy.y);
                        Vector2 sizeLocal = new Vector2(sizeWorld.x / sx, sizeWorld.y / sy);
                        Vector2 centerLocal = cardObject.transform.InverseTransformPoint(centerWorld);
                        
                        col.size = sizeLocal;
                        col.offset = centerLocal;
                    }
                }
            }

            // IMPORTANTE: Actualizar el CardUI del overlay con las estadísticas correctas
            var cardUI = cardObject.GetComponent<CardUI>();
            if (cardUI != null)
            {
                Sprite frontSprite = monsterData.frontSprite;
                if (frontSprite == null && !string.IsNullOrEmpty(monsterData.frontSpritePath))
                {
                    frontSprite = Resources.Load<Sprite>(monsterData.frontSpritePath);
                }
                cardUI.SetCardData(monsterData, frontSprite, null);
            }

            // ACTUALIZAR textos TMP dentro del overlay si los tiene
            var overlayTexts = cardObject.GetComponentsInChildren<TMP_Text>(true);
            int updatedCount = 0;
            foreach (var txt in overlayTexts)
            {
                string objName = txt.gameObject.name.ToLower();
                
                if (objName.Contains("hp") || objName.Contains("health") || objName.Contains("vida"))
                {
                    txt.text = monsterData.health.ToString();
                    updatedCount++;
                }
                else if (objName.Contains("dice") || objName.Contains("dado") || objName.Contains("req"))
                {
                    int req = Mathf.Min(6, Mathf.Max(1, monsterData.diceRequirement) + DiceBonusFor(monsterData)); // un d6 no pasa de 6: el requisito máximo es 6
                    txt.text = $"{req}+";
                    updatedCount++;
                }
                else if (objName.Contains("attack") || objName.Contains("ataque") || objName.Contains("atk"))
                {
                    txt.text = GameManager.MonsterAttack(monsterData).ToString();
                    updatedCount++;
                }
            }
            
            if (updatedCount > 0)
            {
                // Debug.Log($"[MonsterSlot] Overlay '{monsterData.cardName}' añadido a pila (nivel {overlayStack.Count}): Actualizados {updatedCount} textos internos");
            }

            PlaySpawnAnimationFor(cardObject, () => { if (previousTop != null && GetTopCardObject() != previousTop) HideCardVisually(previousTop); });
        }

        // Ocultar la carta base también si es el primer overlay (con animación, se oculta al llegar la nueva: ver PlaySpawnAnimationFor arriba)
        if (overlayStack.Count == 1 && monsterCardObject != null && (cardObject == null || cardAnchor == null))
        {
            HideCardVisually(monsterCardObject);
        }

        // ASEGURAR que solo el top esté habilitado para interacciones
        UpdateInteractionStates();

        // Actualizar textos contra el overlay actual (monstruo activo)
        EnsureStatTextsBound();
        UpdateHealthDisplay();
        UpdateDiceDisplay();
        UpdateAttackDisplay();
    }

    /// <summary>
    /// Oculta visualmente un GameObject de carta (sprites, textos e imágenes)
    /// </summary>
    private void HideCardVisually(GameObject cardObj)
    {
        if (cardObj == null) return;
        
        // Ocultar TODOS los SpriteRenderer (no solo el principal, sino también íconos)
        var allSprites = cardObj.GetComponentsInChildren<SpriteRenderer>(true);
        foreach (var sr in allSprites)
        {
            sr.enabled = false;
        }
        
        // Ocultar todos los textos
        var texts = cardObj.GetComponentsInChildren<TMP_Text>(true);
        foreach (var txt in texts)
        {
            txt.enabled = false;
        }
        
        // Ocultar todas las imágenes UI (íconos, etc.)
        var images = cardObj.GetComponentsInChildren<UnityEngine.UI.Image>(true);
        foreach (var img in images)
        {
            img.enabled = false;
        }
    }

    /// <summary>
    /// Muestra visualmente un GameObject de carta (sprites, textos e imágenes)
    /// </summary>
    private void ShowCardVisually(GameObject cardObj)
    {
        if (cardObj == null) return;
        
        // Mostrar TODOS los SpriteRenderer (no solo el principal, sino también íconos)
        var allSprites = cardObj.GetComponentsInChildren<SpriteRenderer>(true);
        foreach (var sr in allSprites)
        {
            sr.enabled = true;
        }
        
        // Mostrar todos los textos
        var texts = cardObj.GetComponentsInChildren<TMP_Text>(true);
        foreach (var txt in texts)
        {
            txt.enabled = true;
        }
        
        // Mostrar todas las imágenes UI (íconos, etc.)
        var images = cardObj.GetComponentsInChildren<UnityEngine.UI.Image>(true);
        foreach (var img in images)
        {
            img.enabled = true;
        }
    }

    /// <summary>
    /// Actualiza los estados de interacción de todas las cartas en la pila
    /// </summary>
    private void UpdateInteractionStates()
    {
        // Deshabilitar la carta base si hay overlays
        if (monsterCardObject != null)
        {
            bool hasOverlays = overlayStack.Count > 0;
            SetCardInteractionEnabled(monsterCardObject, !hasOverlays);
        }
        
        // Deshabilitar todos los overlays excepto el último
        for (int i = 0; i < overlayStack.Count; i++)
        {
            bool isTop = (i == overlayStack.Count - 1);
            SetCardInteractionEnabled(overlayStack[i].gameObject, isTop);
        }
    }

    /// <summary>
    /// Habilita/deshabilita la interacción (WorldTargetable y collider) de una carta
    /// </summary>
    private void SetCardInteractionEnabled(GameObject cardObj, bool enabled)
    {
        if (cardObj == null) return;
        
        var wt = cardObj.GetComponent<WorldTargetable>();
        if (wt != null) wt.enabled = enabled;
        
        var col = cardObj.GetComponent<BoxCollider2D>();
        if (col != null) col.enabled = enabled;
    }

    /// <summary>El monstruo base del espacio (debajo de todo); null si no hay (p.ej. solo hay cartas colocadas desde el mazo).</summary>
    public CardData GetBaseMonster() => currentMonster;

    /// <summary>Todos los monstruos del espacio (el de arriba y los tapados), sin repetir.</summary>
    public void CollectMonsterData(System.Collections.Generic.List<CardData> into)
    {
        if (into == null) return;
        if (currentMonster != null && !into.Contains(currentMonster)) into.Add(currentMonster);
        foreach (var o in overlayStack) if (o.data != null && !into.Contains(o.data)) into.Add(o.data);
    }

    /// <summary>Monstruos colocados encima (de abajo hacia arriba).</summary>
    public List<CardData> GetOverlayMonsters()
    {
        var list = new List<CardData>();
        foreach (var o in overlayStack) list.Add(o.data);
        return list;
    }

    /// <summary>Fin de turno: los monstruos TAPADOS (debajo de la carta de arriba) también recuperan toda su vida.</summary>
    public void HealCoveredMonstersToFull()
    {
        var top = CurrentMonster;
        if (currentMonster != null && currentMonster != top) HealToFull(currentMonster);
        foreach (var o in overlayStack) if (o.data != null && o.data != top) HealToFull(o.data);
    }

    private static void HealToFull(CardData m)
    {
        if (m == null || m.sourceScriptableObject == null) return;
        int max = GameManager.MonsterMaxHealth(m); // Red Champions: +1
        if (m.health < max) m.health = max;
    }

    public bool HasOverlay()
    {
        return overlayStack.Count > 0;
    }

    /// <summary>
    /// Elimina solo el monstruo superior (overlay), manteniendo el monstruo base en el slot.
    /// </summary>
    public void RemoveTopMonsterOnly()
    {
        if (overlayStack.Count == 0) return;
        
        // Obtener el último overlay
        var topOverlay = overlayStack[overlayStack.Count - 1];
        
        if (topOverlay.gameObject != null)
        {
            // IMPORTANTE: Matar TODAS las animaciones DOTween del overlay antes de destruirlo
            var t = topOverlay.gameObject.transform;
            if (t != null) t.DOKill(true);
            
            // Matar animaciones del SpriteRenderer también
            var sr = topOverlay.gameObject.GetComponent<SpriteRenderer>();
            if (sr == null) sr = topOverlay.gameObject.GetComponentInChildren<SpriteRenderer>();
            if (sr != null) sr.DOKill(true);
            
            var wt = topOverlay.gameObject.GetComponent<WorldTargetable>();
            if (wt != null) wt.monsterCardUI = null;
            
            Destroy(topOverlay.gameObject);
        }
        
        // Remover de la pila
        overlayStack.RemoveAt(overlayStack.Count - 1);

        // Si aún hay overlays, mostrar el siguiente
        if (overlayStack.Count > 0)
        {
            var nextTop = overlayStack[overlayStack.Count - 1];
            ShowCardVisually(nextTop.gameObject);
            UpdateInteractionStates();
        }
        else
        {
            // No hay más overlays, mostrar y habilitar la carta base
            if (monsterCardObject != null)
            {
                ShowCardVisually(monsterCardObject);
                SetCardInteractionEnabled(monsterCardObject, true);
            }
        }

        // Re-vincular textos a la carta activa (que ahora es el siguiente overlay o la base)
        EnsureStatTextsBound();
        UpdateHealthDisplay();
        UpdateDiceDisplay();
        UpdateAttackDisplay();
    }

    /// <summary>
    /// Vincula automáticamente los TMP_Text si no están asignados
    /// </summary>
    private void EnsureStatTextsBound()
    {
        bool missingHealth = (healthText == null);
        bool missingDice = (diceText == null);
        bool missingAttack = (attackText == null);

        if (!missingHealth && !missingDice && !missingAttack)
        {
            return; // todo ya asignado
        }

        // Preferir textos dentro del objeto de carta ACTIVO (overlay si existe, sino base)
        var topObj = GetTopCardObject();
        if (topObj != null)
        {
            TryBindByHints(topObj.transform, ref missingHealth, ref missingDice, ref missingAttack);
            if (missingHealth || missingDice || missingAttack)
                TryBindTextsFromHierarchy(topObj.transform, ref missingHealth, ref missingDice, ref missingAttack);
        }

        // Luego intentar en el propio slot si aún faltan
        if (missingHealth || missingDice || missingAttack)
        {
            TryBindByHints(transform, ref missingHealth, ref missingDice, ref missingAttack);
            if (missingHealth || missingDice || missingAttack)
                TryBindTextsFromHierarchy(transform, ref missingHealth, ref missingDice, ref missingAttack);
        }

        // Fallback: si sigue faltando ATK y tenemos varios TMP_Text, intentar asignar el que no sea HP ni Dice
        if (attackText == null)
        {
            TMP_Text candidate = FindAttackCandidate();
            if (candidate != null)
            {
                attackText = candidate;
                missingAttack = false;
                // Debug.Log($"[MonsterSlot] Fallback: asignado attackText => {candidate.gameObject.name}");
            }
        }

        if (healthText == null || diceText == null || attackText == null)
        {
            // Si aún no hay carta asignada, es normal que no se puedan auto-asignar en Awake; no advertir todavía
            if (monsterCardObject == null)
                return;

            // Listar TMP_Text encontrados para facilitar diagnóstico
            var allTexts = new System.Text.StringBuilder();
            var list = GetComponentsInChildren<TMP_Text>(true);
            foreach (var t in list)
            {
                allTexts.AppendLine(" - " + GetHierarchyPath(t.transform));
            }
            if (monsterCardObject != null)
            {
                var list2 = monsterCardObject.GetComponentsInChildren<TMP_Text>(true);
                foreach (var t in list2)
                {
                    allTexts.AppendLine(" * " + GetHierarchyPath(t.transform));
                }
            }
            if (overlayStack.Count > 0)
            {
                var topOverlay = overlayStack[overlayStack.Count - 1];
                if (topOverlay.gameObject != null)
                {
                    var list3 = topOverlay.gameObject.GetComponentsInChildren<TMP_Text>(true);
                    foreach (var t in list3)
                    {
                        allTexts.AppendLine(" ^ " + GetHierarchyPath(t.transform));
                    }
                }
            }
            Debug.LogWarning($"[MonsterSlot] No se pudieron auto-asignar todos los textos (HP:{healthText!=null} Dice:{diceText!=null} ATK:{attackText!=null}). Asigna en el Inspector si es necesario.\nTMP_Text encontrados:\n{allTexts}");
        }
    }

    private void TryBindTextsFromHierarchy(Transform root, ref bool missingHealth, ref bool missingDice, ref bool missingAttack)
    {
        var texts = root.GetComponentsInChildren<TMP_Text>(true);
        if (texts == null) return;

        foreach (var t in texts)
        {
            string n = t.gameObject.name.ToLowerInvariant();

            if (missingHealth && (n.Contains("hp") || n.Contains("health") || n.Contains("vida") || n.Contains("hearts") || n.Contains("heart")))
            {
                healthText = t;
                missingHealth = false;
                // Debug.Log($"[MonsterSlot] Auto-asignado healthText => {t.gameObject.name}");
                continue;
            }

            if (missingDice && (n.Contains("dice") || n.Contains("dado") || n.Contains("req") || n.Contains("require") || n.Contains("roll")))
            {
                diceText = t;
                missingDice = false;
                // Debug.Log($"[MonsterSlot] Auto-asignado diceText => {t.gameObject.name}");
                continue;
            }

            if (missingAttack && (n.Contains("atk") || n.Contains("attack") || n.Contains("daño") || n.Contains("damage") || n.Contains("dmg") || n.Contains("sword") || n.Contains("power") || n.Contains("hit")))
            {
                attackText = t;
                missingAttack = false;
                // Debug.Log($"[MonsterSlot] Auto-asignado attackText => {t.gameObject.name}");
                continue;
            }
        }
    }

    private void TryBindByHints(Transform root, ref bool missingHealth, ref bool missingDice, ref bool missingAttack)
    {
        if (root == null) return;
        var texts = root.GetComponentsInChildren<TMP_Text>(true);
        foreach (var t in texts)
        {
            string name = t.gameObject.name;
            string low = name.ToLowerInvariant();

            if (missingHealth && !string.IsNullOrEmpty(healthTextNameHint) && low.Contains(healthTextNameHint.ToLowerInvariant()))
            {
                healthText = t; missingHealth = false; // Debug.Log($"[MonsterSlot] Hint asignó healthText => {name}");
            }
            if (missingDice && !string.IsNullOrEmpty(diceTextNameHint) && low.Contains(diceTextNameHint.ToLowerInvariant()))
            {
                diceText = t; missingDice = false; // Debug.Log($"[MonsterSlot] Hint asignó diceText => {name}");
            }
            if (missingAttack && !string.IsNullOrEmpty(attackTextNameHint) && low.Contains(attackTextNameHint.ToLowerInvariant()))
            {
                attackText = t; missingAttack = false; // Debug.Log($"[MonsterSlot] Hint asignó attackText => {name}");
            }
        }
    }

    private TMP_Text FindAttackCandidate()
    {
        // Reunir todos los TMP_Text en slot y carta
        var list = new System.Collections.Generic.List<TMP_Text>();
        list.AddRange(GetComponentsInChildren<TMP_Text>(true));
        if (monsterCardObject != null)
            list.AddRange(monsterCardObject.GetComponentsInChildren<TMP_Text>(true));

        // Excluir los ya asignados
        list.RemoveAll(t => t == null || t == healthText || t == diceText);

        // Preferir uno cuyo nombre contenga números o que esté cerca de un icono de espada, etc. (simplificado: devuelve el primero)
        return list.Count > 0 ? list[0] : null;
    }

    private static string GetHierarchyPath(Transform t)
    {
        if (t == null) return "<null>";
        System.Collections.Generic.Stack<string> parts = new System.Collections.Generic.Stack<string>();
        var cur = t;
        while (cur != null)
        {
            parts.Push(cur.name);
            cur = cur.parent;
        }
        return string.Join("/", parts.ToArray());
    }

    internal GameObject GetTopCardObject()
    {
        if (overlayStack.Count > 0)
        {
            return overlayStack[overlayStack.Count - 1].gameObject;
        }
        return monsterCardObject;
    }

    /// <summary>
    /// Remueve el monstruo de este slot
    /// </summary>
    public void ClearMonster()
    {
        // Eliminar todos los overlays
        foreach (var overlay in overlayStack)
        {
            if (overlay.gameObject != null)
            {
                var tOv = overlay.gameObject.transform;
                if (tOv != null) tOv.DOKill(true);
                
                // Matar animaciones del SpriteRenderer del overlay
                var srOv = overlay.gameObject.GetComponent<SpriteRenderer>();
                if (srOv == null) srOv = overlay.gameObject.GetComponentInChildren<SpriteRenderer>();
                if (srOv != null) srOv.DOKill(true);
                
                var wt = overlay.gameObject.GetComponent<WorldTargetable>();
                if (wt != null) wt.monsterCardUI = null;
                Destroy(overlay.gameObject);
            }
        }
        overlayStack.Clear();
        
        // Si la preview está mostrando este monstruo, ocultarla
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.IsShowingMonster(this))
        {
            CardPreviewUI.Instance.HidePreview();
        }

        if (monsterCardObject != null)
        {
            // Detener tweens activos para evitar errores de DOTween sobre objetos destruidos
            var t = monsterCardObject.transform;
            if (t != null)
            {
                t.DOKill(true);
            }
            
            // Matar animaciones del SpriteRenderer de la carta base
            var sr = monsterCardObject.GetComponent<SpriteRenderer>();
            if (sr == null) sr = monsterCardObject.GetComponentInChildren<SpriteRenderer>();
            if (sr != null) sr.DOKill(true);
            
            // Limpiar WorldTargetable en la carta si existe
            var cardWT = monsterCardObject.GetComponent<WorldTargetable>();
            if (cardWT != null)
            {
                cardWT.monsterCardUI = null;
            }
            Destroy(monsterCardObject);
            monsterCardObject = null;
        }

        currentMonster = null;

        // Limpiar WorldTargetable si existe
        var worldTargetable = GetComponent<WorldTargetable>();
        if (worldTargetable != null)
        {
            worldTargetable.monsterCardUI = null;
        }

        // Limpiar UI
        if (healthText != null) healthText.text = "";
        if (diceText != null) diceText.text = "";
        if (attackText != null) attackText.text = "";

        // Forzar re-autoasignación para el próximo monstruo
        healthText = null;
        diceText = null;
        attackText = null;
    }

    // ---- Color de las estadísticas: rojo mientras un efecto las tenga por encima de su valor inicial ----
    private readonly System.Collections.Generic.Dictionary<TMP_Text, Color> _statBaseColor = new System.Collections.Generic.Dictionary<TMP_Text, Color>();
    private static readonly Color BuffedStatColor = new Color(0.9f, 0.1f, 0.1f, 1f);
    private static readonly Color DebuffedStatColor = new Color(0.1f, 0.75f, 0.2f, 1f); // verde: un efecto la bajó (dado/ataque)

    /// <summary>Valor inicial de la carta (0 = vida, 1 = dado, 2 = ataque). Si no hay asset de origen, devuelve int.MaxValue (no se tiñe).</summary>
    private static int BaseStat(CardData c, int which)
    {
        var so = c != null ? c.sourceScriptableObject : null;
        if (so == null) return int.MaxValue;
        return which == 0 ? so.health : which == 1 ? Mathf.Max(1, so.diceRequirement) : so.attackDamage;
    }

    private void TintStat(TMP_Text t, int current, int baseValue, bool greenWhenLower = false)
    {
        if (t == null) return;
        if (!_statBaseColor.TryGetValue(t, out var original)) { original = t.color; _statBaseColor[t] = original; }
        t.color = current > baseValue ? BuffedStatColor
                : (greenWhenLower && baseValue != int.MaxValue && current < baseValue) ? DebuffedStatColor
                : original;
    }

    /// <summary>
    /// Actualiza el display de vida
    /// </summary>
    public void UpdateHealthDisplay()
    {
        if (healthText != null && CurrentMonster != null)
        {
            healthText.text = Mathf.Max(0, CurrentMonster.health).ToString(); // nunca se muestra vida negativa
            TintStat(healthText, CurrentMonster.health, BaseStat(CurrentMonster, 0));
            if (CurrentMonster.lowHealthAttackBonus > 0 && attackText != null) UpdateAttackDisplay(); // Gemini: su ataque depende de la vida
            if (CurrentMonster.lowHealthDiceBonus != 0) UpdateDiceDisplay(); // Larry Jr. / Mask of Infamy: su dado depende de la vida
            // Debug.Log($"[MonsterSlot] UpdateHealthDisplay: {currentMonster.cardName} - HP: {currentMonster.health}");
        }
        else
        {
            Debug.LogWarning($"[MonsterSlot] UpdateHealthDisplay fallado - healthText: {healthText != null}, currentMonster: {CurrentMonster != null}");
        }
        
        // IMPORTANTE: Si hay overlay, actualizar también los textos internos del overlay superior
        if (HasOverlay())
        {
            var topOverlay = overlayStack[overlayStack.Count - 1];
            if (topOverlay.gameObject != null)
            {
                var overlayTexts = topOverlay.gameObject.GetComponentsInChildren<TMP_Text>(true);
                foreach (var txt in overlayTexts)
                {
                    string objName = txt.gameObject.name.ToLower();
                    if (objName.Contains("hp") || objName.Contains("health") || objName.Contains("vida"))
                    {
                        txt.text = topOverlay.data.health.ToString();
                        TintStat(txt, topOverlay.data.health, BaseStat(topOverlay.data, 0));
                    }
                }
            }
        }
    }

    /// <summary>Bonificación global al dado de los monstruos (Baby Haunt en el turno de su dueño).</summary>
    public static int DiceBonus() => GameManager.Instance != null ? GameManager.Instance.MonsterDiceBonus() : 0;
    /// <summary>Lo de arriba + Delirium (+1 al dado de los OTROS monstruos).</summary>
    public static int DiceBonusFor(CardData m) => GameManager.Instance != null ? GameManager.Instance.MonsterDiceBonusFor(m) : 0;

    /// <summary>
    /// Actualiza el display del requisito de dado
    /// </summary>
    public void UpdateDiceDisplay()
    {
        if (diceText != null && CurrentMonster != null)
        {
            int req = Mathf.Min(6, Mathf.Max(1, CurrentMonster.diceRequirement) + DiceBonusFor(CurrentMonster)); // Baby Haunt: +1 en el turno de su dueño (en rojo)
            diceText.text = $"{req}+";
            TintStat(diceText, req, BaseStat(CurrentMonster, 1), true);
            // Debug.Log($"[MonsterSlot] UpdateDiceDisplay: {currentMonster.cardName} - Dice: {req}+");
        }
        else
        {
            Debug.LogWarning($"[MonsterSlot] UpdateDiceDisplay fallado - diceText: {diceText != null}, currentMonster: {CurrentMonster != null}");
        }
        
        // IMPORTANTE: Si hay overlay, actualizar también los textos internos del overlay superior
        if (HasOverlay())
        {
            var topOverlay = overlayStack[overlayStack.Count - 1];
            if (topOverlay.gameObject != null)
            {
                var overlayTexts = topOverlay.gameObject.GetComponentsInChildren<TMP_Text>(true);
                foreach (var txt in overlayTexts)
                {
                    string objName = txt.gameObject.name.ToLower();
                    if (objName.Contains("dice") || objName.Contains("dado") || objName.Contains("req"))
                    {
                        int req = Mathf.Min(6, Mathf.Max(1, topOverlay.data.diceRequirement) + DiceBonusFor(topOverlay.data));
                        txt.text = $"{req}+";
                        TintStat(txt, req, BaseStat(topOverlay.data, 1), true);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Actualiza el display de ataque
    /// </summary>
    public void UpdateAttackDisplay()
    {
        if (attackText != null && CurrentMonster != null)
        {
            int atk = GameManager.MonsterAttack(CurrentMonster); // Gemini: +1 a 1 de vida
            attackText.text = atk.ToString();
            TintStat(attackText, atk, BaseStat(CurrentMonster, 2), true);
            // Debug.Log($"[MonsterSlot] UpdateAttackDisplay: {currentMonster.cardName} - ATK: {currentMonster.attackDamage}");
        }
        else
        {
            Debug.LogWarning($"[MonsterSlot] UpdateAttackDisplay fallado - attackText: {attackText != null}, currentMonster: {CurrentMonster != null}");
        }
        
        // IMPORTANTE: Si hay overlay, actualizar también los textos internos del overlay superior
        if (HasOverlay())
        {
            var topOverlay = overlayStack[overlayStack.Count - 1];
            if (topOverlay.gameObject != null)
            {
                var overlayTexts = topOverlay.gameObject.GetComponentsInChildren<TMP_Text>(true);
                foreach (var txt in overlayTexts)
                {
                    string objName = txt.gameObject.name.ToLower();
                    if (objName.Contains("attack") || objName.Contains("ataque") || objName.Contains("atk"))
                    {
                        int oatk = GameManager.MonsterAttack(topOverlay.data);
                        txt.text = oatk.ToString();
                        TintStat(txt, oatk, BaseStat(topOverlay.data, 2), true);
                    }
                }
            }
        }
    }

    /// <summary>
    /// Verifica si hay un monstruo en este slot
    /// </summary>
    public bool HasMonster()
    {
        return CurrentMonster != null;
    }

    /// <summary>
    /// Obtiene los datos del monstruo actual
    /// </summary>
    public CardData GetMonsterData()
    {
        return CurrentMonster;
    }

    private static Sprite s_monsterHeartNormal, s_monsterHeartBlue;

    /// <summary>Yum Heart: cambia el icono de corazón de la carta (HealthIcon) a su versión azul / normal.</summary>
    public void SetDamageShieldVisual(bool on)
    {
        var obj = GetTopCardObject();
        if (obj == null) return;
        if (s_monsterHeartNormal == null) s_monsterHeartNormal = Resources.Load<Sprite>("Elementos/monster_icon_heart");
        if (s_monsterHeartBlue == null) s_monsterHeartBlue = Resources.Load<Sprite>("Elementos/monster_icon_heart_blue");
        foreach (var sr in obj.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (sr.gameObject.name == "HealthIcon")
            {
                var s = on ? s_monsterHeartBlue : s_monsterHeartNormal;
                if (s != null) sr.sprite = s;
            }
        }
    }

    /// <summary>
    /// Obtiene el GameObject visual del monstruo
    /// </summary>
    public GameObject GetMonsterObject()
    {
        return GetTopCardObject();
    }

    /// <summary>
    /// Animación cuando el monstruo recibe daño
    /// </summary>
    private float _lastDamageAnimAt = -10f;

    public void PlayTakeDamageAnimation()
    {
        var topObj = GetTopCardObject();
        if (topObj == null) return;
        // Algunos efectos animan antes de aplicar el daño y DamageMonster vuelve a animar: un solo golpe por instancia de daño
        if (Time.unscaledTime - _lastDamageAnimAt < 0.45f) return;
        _lastDamageAnimAt = Time.unscaledTime;
        if (GameAudioHooks.ExplosiveSourceNow()) GameAudioHooks.PlayExplosion(); // daño de una explosión
        AudioManager.PlayAny(GameAudioHooks.MonsterGruntSfx, 1f, 0.05f, 0.05f);

        // Sacudida + destello rojo, blindados: siempre vuelven a la posición y color de reposo (aunque se encadenen golpes)
        SafeFx.Shake(topObj.transform, 0.3f, new Vector3(0.1f, 0.05f, 0f), 20);
        var spriteRenderer = topObj.GetComponent<SpriteRenderer>();
        if (spriteRenderer == null) spriteRenderer = topObj.GetComponentInChildren<SpriteRenderer>();
        SafeFx.Flash(spriteRenderer, Color.red, 0.1f);
    }

    /// <summary>
    /// Animación cuando el monstruo ataca
    /// </summary>
    public void PlayAttackAnimation()
    {
        var atkObj = GetTopCardObject();
        if (atkObj == null) return;
        // (sin sonido propio: ya suena el daño que recibe el jugador)

        // Embestida blindada: vuelve siempre a su posición/rotación de reposo (antes, un ataque cortado a medias la dejaba corrida)
        SafeFx.Lunge(atkObj.transform, new Vector3(0.3f, 0f, 0f), -10f, 0.15f, 0.2f);
    }

    /// <summary>
    /// Animación visual cuando el monstruo activa un efecto/trigger de combate
    /// (pequeño pulso + flash amarillo)
    /// </summary>
    public void PlayTriggerAnimation()
    {
        var trigObj = GetTopCardObject();
        if (trigObj == null) return;

        var sr = trigObj.GetComponent<SpriteRenderer>();
        if (sr == null) sr = trigObj.GetComponentInChildren<SpriteRenderer>();
        // Pulso + destello amarillo, blindados (antes la escala "base" se leía a mitad de otro pulso y la carta crecía)
        SafeFx.Pulse(trigObj.transform, 1.08f, 0.12f, 0.18f);
        SafeFx.Flash(sr, new Color(1f, 0.92f, 0.3f), 0.12f);
    }

    /// <summary>
    /// Animación de curación (flash verde suave)
    /// </summary>
    public void PlayHealAnimation()
    {
        var healObj = GetTopCardObject();
        if (healObj == null) return;

        var sr = healObj.GetComponent<SpriteRenderer>();
        if (sr == null) sr = healObj.GetComponentInChildren<SpriteRenderer>();
        // Pulso suave + destello verde, blindados
        SafeFx.Pulse(healObj.transform, 1.05f, 0.12f, 0.2f);
        SafeFx.Flash(sr, new Color(0.55f, 1f, 0.55f), 0.15f);
    }

    /// <summary>
    /// Animación cuando se coloca un monstruo en el slot: sale del mazo de Monstruos boca abajo, llega al espacio y se da vuelta.
    /// </summary>
    /// <summary>Hasta este momento (Time.unscaledTime) las cartas que aparecen en los espacios no suenan (al cargar una partida).</summary>
    public static float MuteRevealUntil;

    private void PlaySpawnAnimation()
    {
        if (monsterCardObject == null) return;
        PlaySpawnAnimationFor(monsterCardObject);
    }

    private void PlaySpawnAnimationFor(GameObject cardObj, System.Action afterDeal = null)
    {
        if (cardObj == null) { afterDeal?.Invoke(); return; }
        var sr = cardObj.GetComponent<SpriteRenderer>();
        if (sr == null) sr = cardObj.GetComponentInChildren<SpriteRenderer>();
        var obj = cardObj;
        var dealt = CurrentMonster; // la carta que sale ahora del mazo
        if (IsItemSlot) { RecalcCollider(obj); afterDeal?.Invoke(); return; } // The Revenant: no sale del mazo, se voltea sobre la carta del objeto
        bool mute = Time.unscaledTime < MuteRevealUntil; // armando el tablero de un guardado: sin rugidos
        CardDealFx.Deal(cardObj.transform, sr, IsRoomSlot ? DeckType.Room : DeckType.Monster, () =>
        {
            RecalcCollider(obj);
            if (!IsRoomSlot && !mute) GameAudioHooks.PlayMonsterRevealed(dealt != null ? dealt : CurrentMonster); // ruge / maldición / evento / cofre
            afterDeal?.Invoke();
        });
    }

    /// <summary>Reajusta el collider de la carta a su tamaño final (tras la animación de entrada).</summary>
    private static void RecalcCollider(GameObject cardObj)
    {
        if (cardObj == null) return;
        var col = cardObj.GetComponent<BoxCollider2D>();
        var sr = cardObj.GetComponent<SpriteRenderer>();
        if (sr == null) sr = cardObj.GetComponentInChildren<SpriteRenderer>();
        if (col == null || sr == null) return;
        var bounds = sr.bounds;
        Vector3 lossy = cardObj.transform.lossyScale;
        float sx = Mathf.Approximately(lossy.x, 0f) ? 1f : lossy.x;
        float sy = Mathf.Approximately(lossy.y, 0f) ? 1f : lossy.y;
        col.size = new Vector2(bounds.size.x / sx, bounds.size.y / sy);
        col.offset = cardObj.transform.InverseTransformPoint(bounds.center);
    }

    /// <summary>
    /// Activa/Desactiva un resaltado visual persistente indicando que este monstruo está en combate.
    /// </summary>
    public void SetCombatHighlight(bool on)
    {
        combatHighlighted = on;
        var obj = GetTopCardObject();
        if (obj == null) return;

        var sr = obj.GetComponent<SpriteRenderer>();
        if (sr == null) sr = obj.GetComponentInChildren<SpriteRenderer>();
        if (sr == null) return;
        SafeFx.SettleColor(sr); // no tomar como "color original" el rojo/amarillo de un destello a medias

        if (on)
        {
            // Guardar color original solo la primera vez que activamos highlight
            if (originalSpriteColor == default(Color))
            {
                originalSpriteColor = sr.color;
            }
            // Tinte suave azulado para indicar "enfrentamiento"
            Color tint = new Color(0.8f, 0.9f, 1f, sr.color.a);
            sr.DOKill();
            sr.DOColor(tint, 0.15f).SetEase(Ease.OutQuad);
        }
        else
        {
            // Restaurar color original
            Color restore = (originalSpriteColor == default(Color)) ? Color.white : originalSpriteColor;
            sr.DOKill();
            sr.DOColor(new Color(restore.r, restore.g, restore.b, sr.color.a), 0.15f).SetEase(Ease.OutQuad);
        }
    }
}

