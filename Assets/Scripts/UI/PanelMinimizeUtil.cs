using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>Utilidades compartidas por los paneles que se pueden minimizar (cadena, Sleight of Hand...).</summary>
public static class PanelMinimizeUtil
{
    /// <summary>
    /// ¿El clic de este frame cayó en un espacio vacío? (fuera del panel y de su botón, sin UI clicable debajo
    /// ni objetos del tablero con collider). Solo tiene sentido llamarlo en el frame en que se pulsa el botón del mouse.
    /// </summary>
    public static bool IsEmptySpaceClick(RectTransform panel, RectTransform toggle)
    {
        if (panel == null) return false;
        var canvas = panel.GetComponentInParent<Canvas>();
        Camera uiCam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
        Vector2 mouse = Input.mousePosition;
        if (RectTransformUtility.RectangleContainsScreenPoint(panel, mouse, uiCam)) return false;
        if (toggle != null && toggle.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(toggle, mouse, uiCam)) return false;

        // ¿Hay algo clicable debajo del puntero (botón, carta de la mano...)? Entonces el clic es para eso
        if (EventSystem.current != null)
        {
            var data = new PointerEventData(EventSystem.current) { position = mouse };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            foreach (var h in hits)
                if (h.gameObject != null && ExecuteEvents.GetEventHandler<IPointerClickHandler>(h.gameObject) != null) return false;
        }
        // ¿Un objeto del tablero (carta, objeto, monstruo)? También es para él
        var cam = Camera.main;
        if (cam != null && Physics2D.OverlapPoint(cam.ScreenToWorldPoint(mouse)) != null) return false;
        return true;
    }

    // Paneles que tapan el tablero (cadena, Sleight of Hand...): mientras el puntero está sobre uno de ellos, los objetos del
    // tablero que reaccionan al mouse (OnMouseDown/OnMouseEnter) no deben responder.
    private struct Blocker { public RectTransform rect; public System.Func<bool> active; }
    private static readonly List<Blocker> s_blockers = new List<Blocker>();

    public static void RegisterBlocker(RectTransform rect, System.Func<bool> active)
    {
        if (rect == null) return;
        s_blockers.RemoveAll(b => b.rect == null || b.rect == rect);
        s_blockers.Add(new Blocker { rect = rect, active = active });
    }

    /// <summary>¿El mouse está sobre un panel visible que tapa el tablero? Úsalo al inicio de los OnMouseDown/OnMouseEnter de objetos del mundo.</summary>
    public static bool IsPointerOverBlockingPanel()
    {
        if (CardPreviewUI.BoardInputLocked) return true; // animación de almas/tesoro o victoria: la mesa no responde
        Vector2 mouse = Input.mousePosition;
        // Un elemento de UI clicable (carta del abanico, botón...) bajo el puntero tiene prioridad sobre los objetos del tablero que hay detrás
        if (EventSystem.current != null)
        {
            var data = new PointerEventData(EventSystem.current) { position = mouse };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            foreach (var h in hits)
                if (h.gameObject != null && ExecuteEvents.GetEventHandler<IPointerClickHandler>(h.gameObject) != null) return true;
        }
        if (s_blockers.Count == 0) return false;
        foreach (var b in s_blockers)
        {
            if (b.rect == null || !b.rect.gameObject.activeInHierarchy || (b.active != null && !b.active())) continue;
            var canvas = b.rect.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            if (RectTransformUtility.RectangleContainsScreenPoint(b.rect, mouse, cam)) return true;
        }
        return false;
    }

    /// <summary>¿Hay alguna vista previa de carta abierta (la normal o la de habitaciones)?</summary>
    public static bool IsAnyPreviewOpen()
    {
        if (CardPreviewUI.Instance != null && CardPreviewUI.Instance.IsPreviewShowing) return true;
        return RoomUI.Instance != null && RoomUI.Instance.IsPreviewOpen;
    }
}
