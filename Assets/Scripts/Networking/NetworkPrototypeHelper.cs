using Unity.Netcode;

/// <summary>
/// Chequeo compartido por los puntos de entrada de acción de la UI (atacar, comprar,
/// jugar carta, terminar turno) para decidir si deben pedirle la acción al servidor
/// vía NetworkGameBridge (cuando este proceso es un cliente remoto) o seguir llamando
/// a GameManager directamente como en modo local/hotseat (sin NetworkManager en
/// escena, o cuando este proceso ES el servidor/host).
/// </summary>
public static class NetworkPrototypeHelper
{
    public static bool IsNetworked => NetworkManager.Singleton != null;

    public static bool IsRemoteClient =>
        NetworkManager.Singleton != null && !NetworkManager.Singleton.IsServer;

    /// <summary>
    /// En modo red, ¿el turno actual es el del jugador que ESTE proceso controla?
    /// Fuera de red (hotseat) siempre devuelve true (comportamiento de siempre: cualquiera
    /// puede actuar por el jugador de turno, ya que se comparte la misma pantalla).
    /// Se usa para bloquear los botones de acción (atacar/comprar/jugar carta/terminar
    /// turno) tanto en el host como en los clientes cuando no es su turno — sin esto, el
    /// host podía actuar por cualquier jugador porque GetCurrentPlayer() no distingue
    /// "el jugador de turno" de "el jugador que controlo yo".
    /// </summary>
    /// <summary>Jugador que este proceso controla para jugar cartas: el local en red; el jugador del turno en hotseat.</summary>
    public static PlayerData LocalActingPlayer()
    {
        var gm = GameManager.Instance;
        if (gm == null) return null;
        if (!IsNetworked) return gm.GetCurrentPlayer();
        if (NetworkGameBridge.Instance == null || NetworkGameBridge.Instance.LocalPlayerIndex < 0) return null;
        return gm.GetPlayer(NetworkGameBridge.Instance.LocalPlayerIndex);
    }

    /// <summary>¿Puede el jugador local jugar Loot ahora? (su turno, o respondiendo en la cadena con la habilidad del personaje)</summary>
    public static bool CanPlayLootNow()
    {
        var p = LocalActingPlayer();
        return p != null && GameManager.Instance != null && GameManager.Instance.CanPlayLoot(p);
    }

    /// <summary>¿Puede el jugador local jugar esta carta de su mano ahora?</summary>
    public static bool CanPlayHandCard(CardData data)
    {
        var gm = GameManager.Instance;
        var p = LocalActingPlayer();
        if (gm == null || p == null || data == null || !p.hand.Contains(data)) return false;
        return data.cardType == CardType.Loot ? gm.CanPlayLootCard(p, data) : gm.CanPerformAction(p, "PlayCard");
    }

    public static bool IsMyTurn()
    {
        if (!IsNetworked) return true;
        if (NetworkGameBridge.Instance == null || NetworkGameBridge.Instance.LocalPlayerIndex < 0) return false;
        var current = GameManager.Instance != null ? GameManager.Instance.GetCurrentPlayer() : null;
        return current != null && current.playerId == NetworkGameBridge.Instance.LocalPlayerIndex;
    }

    /// <summary>
    /// ¿Este proceso controla al jugador que tiene pendiente elegir qué descartar por una
    /// penalización de muerte (ApplyDeathPenaltiesRoutine)? A diferencia de IsMyTurn(), esto
    /// puede ser true para un jugador que NO es el del turno actual — cualquiera puede morir
    /// (y tener que pagar penalización) en cualquier momento, no solo en su propio turno. Sin
    /// este chequeo, CardPreviewUI.OnUseClicked bloqueaba por IsMyTurn()==false incluso cuando
    /// el jugador local era legítimamente quien tenía que confirmar su propia selección.
    /// </summary>
    public static bool IsMyDeathPenaltySelection()
    {
        if (!IsNetworked) return true;
        if (NetworkGameBridge.Instance == null || NetworkGameBridge.Instance.LocalPlayerIndex < 0) return false;
        var gm = GameManager.Instance;
        if (gm == null) return false;
        int localIdx = NetworkGameBridge.Instance.LocalPlayerIndex;
        if (gm.IsAwaitingLootDiscardSelection())
        {
            var p = gm.GetLootSelectionPlayer();
            if (p != null && p.playerId == localIdx) return true;
        }
        if (gm.IsAwaitingItemDiscardSelection())
        {
            var p = gm.GetItemSelectionPlayer();
            if (p != null && p.playerId == localIdx) return true;
        }
        return false;
    }
}
