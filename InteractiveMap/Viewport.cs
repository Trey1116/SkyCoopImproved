namespace InteractiveMap;

/// <summary>Which part of a picture is on screen. Picture pixels count from the top left, screen pixels from the bottom left.</summary>
public sealed class Viewport
{
    public double CentreX { get; private set; }
    public double CentreY { get; private set; }

    /// <summary>Screen pixels per picture pixel.</summary>
    public double Zoom { get; private set; } = 1;

    private double m_ImageWidth = 1, m_ImageHeight = 1, m_ScreenWidth = 1, m_ScreenHeight = 1;

    private double FitZoom => Math.Min(m_ScreenWidth / m_ImageWidth, m_ScreenHeight / m_ImageHeight);
    private double MaxZoom => Math.Max(FitZoom, 3 * m_ScreenHeight / 1080);

    public void SetSizes(double imageWidth, double imageHeight, double screenWidth, double screenHeight)
    {
        (m_ImageWidth, m_ImageHeight, m_ScreenWidth, m_ScreenHeight) = (imageWidth, imageHeight, screenWidth, screenHeight);
        Clamp();
    }

    public void Look(double x, double y, double zoom)
    {
        (CentreX, CentreY, Zoom) = (x, y, zoom);
        Clamp();
    }

    public void ShowAll() => Look(m_ImageWidth / 2, m_ImageHeight / 2, FitZoom);

    /// <summary>Zooms while the spot under the cursor stays under the cursor.</summary>
    public void ZoomAt(double screenX, double screenY, double factor)
    {
        (double x, double y) = ToImage(screenX, screenY);
        Zoom *= factor;
        ClampZoom();
        CentreX = x - (screenX - m_ScreenWidth / 2) / Zoom;
        CentreY = y + (screenY - m_ScreenHeight / 2) / Zoom;
        Clamp();
    }

    public void Drag(double screenDeltaX, double screenDeltaY)
    {
        CentreX -= screenDeltaX / Zoom;
        CentreY += screenDeltaY / Zoom;
        Clamp();
    }

    public (double X, double Y) ToImage(double screenX, double screenY) =>
        (CentreX + (screenX - m_ScreenWidth / 2) / Zoom, CentreY - (screenY - m_ScreenHeight / 2) / Zoom);

    /// <summary>Offset from the middle of the screen, with up being positive.</summary>
    public (double X, double Y) FromImage(double x, double y) => ((x - CentreX) * Zoom, (CentreY - y) * Zoom);

    private void ClampZoom() => Zoom = Math.Clamp(Zoom, FitZoom, MaxZoom);

    private void Clamp()
    {
        ClampZoom();
        CentreX = ClampAxis(CentreX, m_ImageWidth, m_ScreenWidth / Zoom);
        CentreY = ClampAxis(CentreY, m_ImageHeight, m_ScreenHeight / Zoom);
    }

    private static double ClampAxis(double centre, double image, double visible) =>
        visible >= image ? image / 2 : Math.Clamp(centre, visible / 2, image - visible / 2);
}
