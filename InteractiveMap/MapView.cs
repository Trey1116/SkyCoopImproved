using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UI;

namespace InteractiveMap;

internal readonly record struct Marker(double X, double Y, double Angle, bool IsDoor);

/// <summary>Draws a map picture with markers over the whole screen.</summary>
internal sealed class MapView
{
    // The markers are drawn at this size on a 1080 pixel high screen.
    private const float MarkerSize = 44;
    private const int MarkerTexture = 96;

    private static readonly Color32 s_Player = new(255, 64, 40, 255);
    private static readonly Color32 s_Teammate = new(70, 230, 90, 255);

    private readonly Viewport m_View = new();
    private GameObject? m_Root;
    private RawImage? m_Picture;
    private RawImage? m_PlayerMarker;
    private Text? m_Title, m_Hint;
    private RawImage? m_TitlePlate, m_HintPlate;
    private Texture2D? m_Arrow, m_Door;
    private readonly List<RawImage> m_TeammateMarkers = new();

    private readonly Dictionary<string, Texture2D> m_Textures = new();
    private Region? m_Region;
    private Marker? m_Player;
    private bool m_CentreWanted;
    private bool m_Dragging;
    private Vector3 m_LastMouse, m_MouseDown;

    internal bool Visible { get; private set; }

    /// <summary>Returns false when the picture can't be read.</summary>
    internal bool Show(Region region, string file)
    {
        if (!m_Root) { Create(); }
        if (!m_Textures.TryGetValue(file, out Texture2D? texture) || !texture)
        {
            texture = new Texture2D(2, 2, TextureFormat.RGB24, true) { hideFlags = HideFlags.HideAndDontSave };
            if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(File.ReadAllBytes(file)), true))
            {
                UnityEngine.Object.Destroy(texture);
                return false;
            }
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Trilinear;
            DropTextures();
            m_Textures[file] = texture;
        }
        m_Picture!.texture = texture;
        m_Region = region;
        m_Title!.text = region.Title;
        m_Hint!.text = Hint(region);
        m_View.SetSizes(region.Width, region.Height, Screen.width, Screen.height);
        m_View.ShowAll();
        m_CentreWanted = true;
        m_Dragging = false;
        m_Root!.SetActive(true);
        Visible = true;
        return true;
    }

    internal void Hide()
    {
        if (m_Root) { m_Root!.SetActive(false); }
        m_Region = null;
        m_Dragging = false;
        Visible = false;
    }

    /// <summary>A picture takes about 100 MB of memory, so at most two are kept.</summary>
    private void DropTextures()
    {
        if (m_Textures.Count < 2) { return; }
        foreach (Texture2D old in m_Textures.Values)
        {
            if (old) { UnityEngine.Object.Destroy(old); }
        }
        m_Textures.Clear();
    }

    private static string Hint(Region region)
    {
        string toGame = $"{Settings.Current.SwitchKey}: game's map     Map by HokuOwl";
        return region == Regions.Island
            ? "Click a region to open it     Right click: back     " + toGame
            : $"Drag to move     Scroll to zoom     {Settings.Current.CentreKey}: centre on me     Right click: all regions     " + toGame;
    }

    /// <summary>Moves the map with the mouse. Returns the picture pixel that was clicked, if any.</summary>
    internal (double X, double Y)? HandleMouse()
    {
        Vector3 mouse = Input.mousePosition;
        float scroll = Input.mouseScrollDelta.y;
        if (scroll != 0) { m_View.ZoomAt(mouse.x, mouse.y, Math.Pow(1.2, Math.Clamp(scroll, -3, 3))); }

        if (Input.GetMouseButtonDown(0))
        {
            m_Dragging = true;
            m_MouseDown = m_LastMouse = mouse;
        }
        if (!m_Dragging) { return null; }

        if (mouse != m_LastMouse)
        {
            m_View.Drag(mouse.x - m_LastMouse.x, mouse.y - m_LastMouse.y);
            m_LastMouse = mouse;
        }
        if (Input.GetMouseButton(0)) { return null; }

        m_Dragging = false;
        bool click = (mouse - m_MouseDown).magnitude < 6 * Screen.height / 1080f;
        return click ? m_View.ToImage(mouse.x, mouse.y) : null;
    }

    internal void CentreOnPlayer()
    {
        if (m_Player is { } player) { m_View.Look(player.X, player.Y, Math.Max(m_View.Zoom, Screen.height / 1080.0)); }
    }

    internal void Draw(Marker? player, List<Marker> teammates)
    {
        if (m_Region == null) { return; }
        m_Player = player;
        m_View.SetSizes(m_Region.Width, m_Region.Height, Screen.width, Screen.height);
        if (m_CentreWanted)
        {
            m_CentreWanted = false;
            CentreOnPlayer();
        }

        float scale = Screen.height / 1080f;
        (double x, double y) = m_View.FromImage(m_Region.Width / 2.0, m_Region.Height / 2.0);
        Place(m_Picture!.rectTransform, x, y, m_Region.Width * m_View.Zoom, m_Region.Height * m_View.Zoom);

        DrawMarker(m_PlayerMarker!, player, scale);
        while (m_TeammateMarkers.Count < teammates.Count)
        {
            m_TeammateMarkers.Add(Picture("Teammate", m_Arrow!, s_Teammate));
            StackTopLayers();
        }
        for (int i = 0; i < m_TeammateMarkers.Count; i++)
        {
            DrawMarker(m_TeammateMarkers[i], i < teammates.Count ? teammates[i] : null, scale * 0.8f);
        }

        PlaceText(m_Title!, m_TitlePlate!, scale, 34, -20 * scale, 56);
        PlaceText(m_Hint!, m_HintPlate!, scale, 18, -Screen.height + 44 * scale, 34);
    }

    private void DrawMarker(RawImage image, Marker? marker, float scale)
    {
        bool show = marker != null;
        if (image.gameObject.activeSelf != show) { image.gameObject.SetActive(show); }
        if (marker is not { } m) { return; }

        Texture2D texture = m.IsDoor ? m_Door! : m_Arrow!;
        if (image.texture != texture) { image.texture = texture; }
        (double x, double y) = m_View.FromImage(m.X, m.Y);
        float size = MarkerSize * scale * Settings.Current.ArrowSize;
        Place(image.rectTransform, x, y, size, size);
        image.rectTransform.localEulerAngles = new Vector3(0, 0, m.IsDoor ? 0 : (float)m.Angle);
    }

    private static void Place(RectTransform rect, double x, double y, double width, double height)
    {
        rect.sizeDelta = new Vector2((float)width, (float)height);
        rect.anchoredPosition = new Vector2((float)x, (float)y);
    }

    private static void PlaceText(Text text, RawImage plate, float scale, float size, float top, float height)
    {
        int fontSize = Mathf.RoundToInt(size * scale);
        if (text.fontSize != fontSize) { text.fontSize = fontSize; }
        text.rectTransform.sizeDelta = new Vector2(Screen.width, height * scale);
        text.rectTransform.anchoredPosition = new Vector2(0, top);
        plate.rectTransform.sizeDelta = new Vector2(text.preferredWidth + 40 * scale, height * scale);
        plate.rectTransform.anchoredPosition = new Vector2(0, top);
    }

    private void Create()
    {
        m_TeammateMarkers.Clear();
        m_Arrow = MarkerPicture((x, y) =>
        {
            // An arrow head pointing up, with a notch in its tail.
            double side = (0.95 - y) * 0.42 - Math.Abs(x);
            double tail = y - (-0.75 + 0.45 * (1 - Math.Abs(x) / 0.72));
            return Math.Min(side, tail);
        });
        m_Door = MarkerPicture((x, y) =>
        {
            double r = Math.Sqrt(x * x + y * y);
            return r < 0.3 ? 0.22 - r : 0.16 - Math.Abs(r - 0.68);
        });

        m_Root = new GameObject("InteractiveMap", Types(Il2CppType.Of<RectTransform>(), Il2CppType.Of<Canvas>()));
        m_Root.hideFlags = HideFlags.HideAndDontSave;
        UnityEngine.Object.DontDestroyOnLoad(m_Root);
        Canvas canvas = m_Root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 2000;

        RawImage background = Picture("Background", null, new Color32(12, 14, 16, 255));
        background.rectTransform.anchorMin = Vector2.zero;
        background.rectTransform.anchorMax = Vector2.one;
        background.rectTransform.sizeDelta = Vector2.zero;

        m_Picture = Picture("Map", null, Color.white);
        m_PlayerMarker = Picture("Player", m_Arrow, s_Player);
        Font font = Font.CreateDynamicFontFromOSFont("Arial", 32);
        m_TitlePlate = Plate("Title plate");
        m_HintPlate = Plate("Hint plate");
        m_Title = Label("Title", font);
        m_Hint = Label("Hint", font);
        m_Root.SetActive(false);
    }

    /// <summary>Teammates go under the player, and all markers go under the text.</summary>
    private void StackTopLayers()
    {
        m_PlayerMarker!.transform.SetAsLastSibling();
        m_TitlePlate!.transform.SetAsLastSibling();
        m_HintPlate!.transform.SetAsLastSibling();
        m_Title!.transform.SetAsLastSibling();
        m_Hint!.transform.SetAsLastSibling();
    }

    private static Il2CppReferenceArray<Il2CppSystem.Type> Types(params Il2CppSystem.Type[] types) => new(types);

    private RawImage Picture(string name, Texture? texture, Color32 colour)
    {
        var item = new GameObject(name, Types(Il2CppType.Of<RectTransform>(), Il2CppType.Of<CanvasRenderer>(), Il2CppType.Of<RawImage>()));
        item.transform.SetParent(m_Root!.transform, false);
        RawImage image = item.GetComponent<RawImage>();
        image.texture = texture;
        image.color = colour;
        image.raycastTarget = false;
        return image;
    }

    /// <summary>A dark box that keeps text readable on top of the map.</summary>
    private RawImage Plate(string name)
    {
        RawImage plate = Picture(name, null, new Color32(12, 14, 16, 200));
        plate.rectTransform.anchorMin = plate.rectTransform.anchorMax = plate.rectTransform.pivot = new Vector2(0.5f, 1);
        return plate;
    }

    private Text Label(string name, Font font)
    {
        var item = new GameObject(name, Types(Il2CppType.Of<RectTransform>(), Il2CppType.Of<CanvasRenderer>(), Il2CppType.Of<Text>()));
        item.transform.SetParent(m_Root!.transform, false);
        Text text = item.GetComponent<Text>();
        text.font = font;
        text.color = Color.white;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        text.rectTransform.anchorMin = text.rectTransform.anchorMax = text.rectTransform.pivot = new Vector2(0.5f, 1);
        Shadow shadow = item.AddComponent<Shadow>();
        shadow.effectColor = Color.black;
        shadow.effectDistance = new Vector2(2, -2);
        return text;
    }

    /// <summary>Makes a white shape with a black edge. The function gives the distance to the edge, positive inside.</summary>
    private static Texture2D MarkerPicture(Func<double, double, double> shape)
    {
        const double Edge = 0.09, Soft = 0.03;
        var pixels = new Color32[MarkerTexture * MarkerTexture];
        for (int row = 0; row < MarkerTexture; row++)
        {
            for (int column = 0; column < MarkerTexture; column++)
            {
                double inside = shape((column + 0.5) * 2 / MarkerTexture - 1, (row + 0.5) * 2 / MarkerTexture - 1);
                byte white = (byte)(255 * Math.Clamp(inside / Soft, 0, 1));
                byte alpha = (byte)(255 * Math.Clamp((inside + Edge) / Soft, 0, 1));
                pixels[row * MarkerTexture + column] = new Color32(white, white, white, alpha);
            }
        }
        var texture = new Texture2D(MarkerTexture, MarkerTexture, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        texture.SetPixels32(new Il2CppStructArray<Color32>(pixels));
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.Apply(false, true);
        return texture;
    }
}
