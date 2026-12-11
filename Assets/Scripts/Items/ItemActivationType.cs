/// <summary>
/// Tipos de activación de objetos (tesoros)
/// </summary>
public enum ItemActivationType
{
    /// <summary>
    /// Objeto pasivo: efecto siempre activo (modificadores de stats, efectos de trigger)
    /// Ejemplos: +1 a tiradas de ataque, +1 vida, robar moneda cuando alguien saca 2
    /// </summary>
    Passive,
    
    /// <summary>
    /// Objeto activo: se carga al inicio del turno, se activa "tapeando" (voltear 90°)
    /// Ejemplos: robar 3 monedas a un jugador, tirar dado para efecto variable
    /// </summary>
    Active,
    
    /// <summary>
    /// Objeto activo de paga: siempre está cargado, requiere pago para activar
    /// Ejemplos: paga 1 loot para hacer X, paga 3 monedas para recargar un objeto
    /// </summary>
    PaidActive
}

/// <summary>
/// Tipos de costo de activación para objetos de paga
/// </summary>
public enum ItemActivationCostType
{
    None,           // Sin costo (objetos Active normales)
    DiscardLoot,    // Descartar N cartas de loot
    PayCoins,       // Pagar N monedas
    PayHealth,      // Pagar N vida
    PayCounters,    // Remover N contadores del propio objeto (ej: The Bone)
    Custom,         // Costo personalizado (implementar en efecto específico)
    GiveItem        // Dar otro objeto no-eterno propio a otro jugador (Donation Machine): el objeto se elige al resolver

}
