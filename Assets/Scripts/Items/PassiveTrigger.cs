using System.Collections.Generic;
using UnityEngine;

/// <summary>Eventos del juego que pueden disparar el efecto pasivo de un objeto (p.ej. un Trinket).</summary>
public enum TriggerEvent
{
    OnGainCoins = 0,   // el dueño ganó monedas (ctx.amount = cantidad)
    OnStartOfTurn = 1, // empieza el turno del dueño
    OnAttackRoll = 2,  // el dueño tira un dado de ataque
    OnTakeDamage = 3,  // el dueño iba a recibir daño (ctx.amount = daño): reemplazo, el daño se retiene hasta decidir la cantidad final (ctx.applyGain)
    OnOtherPlayerDeath = 4, // otro jugador murió
    OnDealCombatDamage = 5, // el dueño causó daño de combate a un monstruo (Brimstone)
}

/// <summary>
/// Efecto pasivo de un objeto: cuando ocurre 'trigger' para su dueño, el efecto entra SOLO en la cadena como un eslabón
/// de tipo Trigger (no se puede cancelar con Butter Bean). Si 'oncePerTurn', tras usarse se marca con una X roja hasta
/// que empiece el siguiente turno (de cualquier jugador).
/// </summary>
[System.Serializable]
public class PassiveTrigger
{
    public TriggerEvent trigger = TriggerEvent.OnGainCoins;
    [Tooltip("Solo una vez por turno: queda marcado con una X roja hasta el inicio del turno de su dueño")]
    public bool oncePerTurn = false;
    [Tooltip("Solo se dispara durante el turno de su dueño (p.ej. Poker Chip, Curved Horn)")]
    public bool onlyOnOwnTurn = false;
    [Tooltip("Solo OnGainCoins: es un REEMPLAZO (\"en lugar de ganar X...\"). La ganancia original se retiene hasta que el efecto decide la cantidad final (Poker Chip)")]
    public bool replacesGain = false;
    public List<CardEffect> effects = new List<CardEffect>();
    [Tooltip("Texto corto que se muestra en la cadena")]
    public string description = "";
}

/// <summary>Datos del suceso que dispara un trigger (p.ej. cuántas monedas se ganaron).</summary>
public class TriggerContext
{
    public int amount;
    /// <summary>Solo en reemplazos: aplica la ganancia FINAL de monedas que decidió el efecto (la original se retuvo).</summary>
    public System.Action<int> applyGain;
}
