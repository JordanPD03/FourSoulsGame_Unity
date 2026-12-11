using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Tipos de modificadores pasivos que pueden aplicar los objetos
/// </summary>
public enum PassiveModifierType
{
    /// <summary>
    /// Modificador de estadística base (+N vida, +N daño, +N a dados)
    /// </summary>
    StatModifier,
    
    /// <summary>
    /// Trigger en evento del juego (robar cuando alguien saca X, daño cuando recibes daño, etc.)
    /// </summary>
    EventTrigger
}

/// <summary>
/// Tipo de estadística a modificar
/// </summary>
public enum StatType
{
    MaxHealth,      // Vida máxima
    AttackDamage,   // Daño de ataque
    DiceRoll,       // Modificador a tiradas de dado (+1 a todos los dados)
    AttackDiceRoll, // Modificador solo a tiradas de ataque
    LootDiceRoll    // Modificador solo a tiradas de loot
}

/// <summary>
/// Define un modificador pasivo de un objeto
/// </summary>
[System.Serializable]
public class PassiveModifier
{
    [Header("Tipo de Modificador")]
    public PassiveModifierType modifierType = PassiveModifierType.StatModifier;
    
    [Header("Stat Modifier Settings")]
    [Tooltip("Tipo de estadística a modificar")]
    public StatType statType = StatType.AttackDamage;
    
    [Tooltip("Cantidad del modificador (+1, +2, -1, etc.)")]
    public int modifierValue = 0;
    
    [Header("Event Trigger Settings")]
    [Tooltip("Descripción del trigger (ej: 'Cuando un jugador saca 2')")]
    public string triggerDescription = "";
    
    [Tooltip("Valor del dado que activa el trigger (0 = cualquier valor)")]
    public int triggerDiceValue = 0;
    
    [Tooltip("Efecto al activarse el trigger")]
    public CardEffect triggerEffect;
    
    /// <summary>
    /// Aplica el modificador de stat al jugador
    /// </summary>
    public void ApplyStatModifier(PlayerData player)
    {
        if (modifierType != PassiveModifierType.StatModifier) return;
        if (player == null) return;
        
        switch (statType)
        {
            case StatType.MaxHealth:
                player.maxHealth += modifierValue;
                // Ajustar vida actual si es necesario
                if (player.health > player.maxHealth) player.health = player.maxHealth;
                // Pruned verbose log
                break;
                
            case StatType.AttackDamage:
                player.attackDamage += modifierValue;
                // Pruned verbose log
                break;
                
            // Los modificadores de dados se manejarán en tiempo real cuando se lance el dado
            case StatType.DiceRoll:
            case StatType.AttackDiceRoll:
            case StatType.LootDiceRoll:
                // Pruned verbose log
                break;
        }
    }
    
    /// <summary>
    /// Remueve el modificador de stat del jugador
    /// </summary>
    public void RemoveStatModifier(PlayerData player)
    {
        if (modifierType != PassiveModifierType.StatModifier) return;
        if (player == null) return;
        
        switch (statType)
        {
            case StatType.MaxHealth:
                player.maxHealth -= modifierValue;
                // Ajustar vida actual si excede el nuevo máximo
                if (player.health > player.maxHealth) player.health = player.maxHealth;
                // Pruned verbose log
                break;
                
            case StatType.AttackDamage:
                player.attackDamage -= modifierValue;
                // Pruned verbose log
                break;
        }
    }
    
    /// <summary>
    /// Obtiene el modificador de dado para un contexto específico
    /// </summary>
    public int GetDiceModifier(string context)
    {
        if (modifierType != PassiveModifierType.StatModifier) return 0;
        
        switch (statType)
        {
            case StatType.DiceRoll:
                return modifierValue; // Aplica a todos los dados
                
            case StatType.AttackDiceRoll:
                return context == "Attack" ? modifierValue : 0;
                
            case StatType.LootDiceRoll:
                return context == "Loot" ? modifierValue : 0;
                
            default:
                return 0;
        }
    }
}
