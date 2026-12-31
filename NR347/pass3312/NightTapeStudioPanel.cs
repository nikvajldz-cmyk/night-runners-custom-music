using System;
using System.Globalization;
using UnityEngine;

internal sealed class NightTapeStudioPanel
{
    private const float BodyOffset = 43f;

    private readonly struct Control
    {
        internal readonly TapeParameter? Key;
        internal readonly string Label;
        internal readonly float Minimum, Maximum, Step;
        internal readonly string Unit;

        internal Control(TapeParameter? key, string label, float minimum, float maximum, float step, string unit = "") =>
            (Key, Label, Minimum, Maximum, Step, Unit) = (key, label, minimum, maximum, step, unit);
    }

    private static readonly string[] EffectNames = { "Night Trip", "Доп. резкость", "Night Tape Classic", "Camcorder", "Night Tape Studio", "Midnight" };
    private static readonly TapeEffect[] DefaultEffectOrder = Enum.GetValues<TapeEffect>();
    private static readonly string[] StackPresetNames = { "Оригинал", "Handycam", "Street VHS", "Worn Tape", "Camcorder", "Night Trip", "Midnight" };
    private static readonly string[] TapePresetNames = { "Оригинал", "Handycam", "Street VHS", "Worn Tape", "My Tape" };
    private static readonly string[] TripPresetNames = { "Оригинал", "Light", "Psychedelic", "Strong", "My Tape" };
    private static readonly string[] TabNames = { "Цвет и свет", "Лента", "Зерно" };
    private static readonly string[] CamcorderTabNames = { "Цвет и свет", "Лента", "Зерно", "Камера SD" };
    internal MountainDetail Mountain;
    internal Action<bool> MountainChanged;
    private int mpPage;
    private static readonly string[] mpTabs={"Цвет","Тон","RGB","Тени","Свет","Сцена"};
    private static readonly string[] mpLabels={"Цветокоррекция","Мягкие тени","Деревья","Асфальт","Нормали","Шероховатость","Снег спереди","Небо (тест)"};
    private static readonly int[] mpOffset={0,4,7,10,13,16};
    private static readonly Control[][] mpControls={
        new Control[]{new(null,"Сила коррекции",0,1,.01f),new(null,"Экспозиция",-2,2,.05f),new(null,"Контраст",.5f,1.6f,.01f),new(null,"Насыщенность",0,2,.01f)},
        new Control[]{new(null,"Температура",-1,1,.01f),new(null,"Оттенок",-1,1,.01f),new(null,"Тоновая кривая",-.5f,.5f,.01f)},
        Channels(0,2),Channels(-.3f,.3f),Channels(-.3f,.3f),
        new Control[]{new(null,"Детали без снега",0,25,1,"%"),new(null,"Детали зимой",0,25,1,"%")}
    };
    private static Control[] Channels(float min,float max)=>new Control[]{new(null,"Красный",min,max,.01f),new(null,"Зелёный",min,max,.01f),new(null,"Синий",min,max,.01f)};
    internal void SelectGarageMountain(){if(IsOpen&&garagePreview){ClearSliderFocus();driveSelected=true;driveTab=3;}}
    internal bool MountainSelected=>driveSelected&&driveTab==3;
    private float mpUntil;
    private string mpText;
    internal void ShowMountainNotice(bool blocked=false){
        string status=!Mountain.enabled.Value?"ВЫКЛ":blocked?"ВКЛ   •   ожидает сцену":
            !Mountain.grade.Value?"ВКЛ   •   цвет выключен":
            Mountain.color[0].Value<=0?"ВКЛ   •   сила 0%":
            "ВКЛ   •   "+MathF.Round(Mountain.color[0].Value*100)+"%";
        mpText="F5    Mountain Pass    "+status;
        mpUntil=Time.realtimeSinceStartup+2.25f;
    }
    internal void DrawMountainNotice(){
        if(mpText==null||Time.realtimeSinceStartup>=mpUntil||(int)Event.current.type!=EventType.Repaint)return;
        float s=Math.Clamp(Screen.height/900f,.7f,1.6f);
        float width=Math.Min(Screen.width-8,402*s);
        var area=new Rect((Screen.width-width)*.5f,14*s,width,36*s);
        var d=GUI.depth;var c=GUI.color;var bg=GUI.backgroundColor;
        try{
            GUI.depth=-6100; GUI.backgroundColor=Color.white;GUI.color=Color.white;
            Fill(area,Header);
            Fill(new Rect(area.x,area.y,4*s,area.height),Mountain.enabled.Value?Accent:Muted);
            Label(area,mpText,15*s,Caption,strong:true,centered:true);
        }finally{GUI.depth=d;GUI.color=c;GUI.backgroundColor=bg;}
    }
    internal void ToggleMountain(){
        Mountain.enabled.Value=!Mountain.enabled.Value;
        ShowMountainNotice();
        MountainChanged(true);
    }
    private static Rect MpRow(Rect panel,float scale)=>new(panel.x+17f*scale,panel.y+(BodyOffset+426f)*scale,208f*scale,30f*scale);
    private static Rect MpFlag(Rect settings,float scale,int i)=>Choice(settings,scale,306f+38f*(i/2),i%2,2);
    private static readonly string[] DriveTabNames = { "Камера", "Графика игры", "Погода" };
    private static readonly string[] Seasons = { "Оригинал", "Дождь", "Зима" };
    private static readonly Control[] WinterControls = {
        new(null, "Снегопад", 0, 100, 5, "%"),
        new(null, "Сугробы", 0, 100, 5, "%"),
        new(null, "Снег на дороге", 0, 100, 5, "%"),
        new(null, "Туман", 0, 100, 5, "%"),
        new(null, "Убрать листву", 0, 100, 5, "%"),
        new(null, "Скорость снегопада", 25, 200, 5, "%")
    };
    private static readonly Control[] RainControls = {
        new(null, "Дождь", 0, 100, 5, "%"),
        new(null, "Лужи", 0, 100, 5, "%"),
        new(null, "Мокрый асфальт", 0, 100, 5, "%"),
        new(null, "Туман", 0, 100, 5, "%"),
        new(null, "Скорость капель", 75, 300, 5, "%"),
        new(null, "Капли на стекле", 0, 100, 5, "%")
    };
    private static readonly Control[] Details = {
        new(null,"Размер частиц",25,200,5,"%"),
        new(null,"Яркость осадков",0,150,5,"%"),
        new(null,"Боковой ветер",0,200,5,"%"),
        new(null,"Шлейф за колёсами",0,150,5,"%"),
        new(null,"Ореолы вокруг фар",0,150,5,"%"),
        new(null,"Всплески на дороге",0,150,5,"%"),
        new(null,"Блеск покрытия",0,100,5,"%"),
        new(null,"Затемнение асфальта",0,100,5,"%")
    };
    private static readonly Control[] SnowDetails = {
        Details[0],Details[1],Details[2],Details[3],Details[4],
        new(null,"Колея от шин",0,100,5,"%"),
        new(null,"Снег на ветках",0,100,5,"%"),
        new(null,"Рельеф сугробов",0,100,5,"%")
    };
    private static readonly Control[] Storm = {
        new(null,"Отражения SSR",0,100,5,"%"),
        new(null,"Шаги SSR",8,40,4,""),
        new(null,"Дворники",0,120,5," /мин"),
        new(null,"След щёток",0,100,5,"%"),
        new(null,"Шум дождя",0,100,5,"%"),
        new(null,"Стук по крыше",0,100,5,"%")
    };
    private int Pages=>Weather?.Mode==1?3:2;
    private int weatherPage;
    private int WeatherRow(int row)=>row+(weatherPage==0?0:weatherPage==1?6:14);
    internal HarunaWeather Weather { get; set; }
    private static readonly string[] CockpitModes = { "Штатный", "Фикс. угол", "Смещение" };
    private static readonly int[] RenderScales = { 0, 50, 67, 75, 80, 90, 100 };
    private static readonly string[] RenderScaleNames = { "Из игры", "50%", "67%", "75%", "80%", "90%", "100%" };
    private static readonly string[] QualityNames = { "Из игры", "Низкие", "Средние", "Высокие", "Выкл." };
    private static readonly string[] GraphicsNames = { "Масштаб рендера", "Тени", "Отражения", "Затенение (AO)" };

    private static readonly Control[] ColorControls =
    {
        new(TapeParameter.EffectStrength, "Общая сила", 0f, 1f, .01f),
        new(TapeParameter.Exposure, "Экспозиция (EV)", -1.5f, 1.5f, .05f),
        new(TapeParameter.Contrast, "Контраст", .5f, 1.5f, .01f),
        new(TapeParameter.Saturation, "Насыщенность", 0f, 1.6f, .01f),
        new(TapeParameter.ColorTemperature, "Теплота цвета", -1f, 1f, .01f),
        new(TapeParameter.HighlightProtection, "Защита фар", 0f, 1f, .01f),
        new(TapeParameter.Vignette, "Виньетка", 0f, .5f, .01f)
    };

    private static readonly Control[] TapeControls =
    {
        new(TapeParameter.TapeStrength, "Сила VHS", 0f, 1f, .01f),
        new(TapeParameter.Softness, "Мягкость картинки", 0f, 1f, .01f),
        new(TapeParameter.ChromaBleed, "Цветовой шлейф", 0f, 2f, .01f),
        new(TapeParameter.LineJitter, "Дрожание строк", 0f, 1.5f, .01f),
        new(TapeParameter.TrackingStrength, "Сила помех снизу", 0f, 1f, .01f),
        new(TapeParameter.SignalWear, "Износ ленты", 0f, 1f, .01f),
        new(TapeParameter.Scanlines, "Полосы развёртки", 0f, .25f, .01f)
    };

    private static readonly Control[] CamcorderControls =
    {
        new(TapeParameter.SDAmount, "Детализация SD", 0f, 1f, .01f),
        new(TapeParameter.CameraResponse, "Отклик камеры", 0f, 1f, .01f),
        new(TapeParameter.HaloStrength, "Мягкий ореол фар", 0f, .35f, .01f),
        new(null, "Смешивание полей", 0f, .30f, .01f)
    };

    private static readonly Control[] ChaseControls =
    {
        new(null, "Смещение FOV сзади", 0f, 25f, 1f, "°")
    };

    private static readonly Control[] FixedCockpitControls =
    {
        new(null, "Угол FOV в салоне", 35f, 110f, 1f, "°"),
        ChaseControls[0]
    };

    private static readonly Control[] OffsetCockpitControls =
    {
        new(null, "Смещение FOV в салоне", 0f, 25f, 1f, "°"),
        ChaseControls[0]
    };

    private static readonly Control[] GrainControls =
    {
        new(TapeParameter.FineGrain, "Сила зерна", 0f, 1f, .01f),
        new(TapeParameter.GrainSize, "Размер зерна", 1f, 4f, .1f),
        new(TapeParameter.TextureStrength, "Шум в тенях", 0f, .6f, .01f)
    };

    private static readonly string[] MidnightNames = { "Оригинал", "Tunnel", "Highway", "Neon", "My Tape" };
    private static readonly Control[] MidnightControls =
    {
        new(TapeParameter.EffectStrength, "Сила эффекта", 0f, 1f, .01f),
        new(TapeParameter.Exposure, "Экспозиция", -1.5f, 1.5f, .01f),
        new(TapeParameter.Contrast, "Контраст", 0.5f, 1.5f, .01f),
        new(TapeParameter.Saturation, "Насыщенность", 0f, 1.6f, .01f),
        new(TapeParameter.ColorTemperature, "Синий ↔ зелёный", -1f, 1f, .01f),
        new(TapeParameter.HighlightProtection, "Детали в тенях", 0f, 1f, .01f),
        new(TapeParameter.TapeStrength, "Тёплый свет", 0f, 1f, .01f),
        new(TapeParameter.Softness, "Мягкость SD", 0f, 1f, .01f),
        new(TapeParameter.ChromaBleed, "Растекание цвета", 0f, 2f, .01f),
        new(TapeParameter.CameraResponse, "Ореолы фонарей", 0f, 1f, .01f),
        new(TapeParameter.TextureStrength, "Шлейф огней", 0f, 0.6f, .01f),
        new(TapeParameter.Vignette, "Виньетка", 0f, 0.5f, .01f),
    };
    private static readonly Control[] TripControls =
    {
        new(TapeParameter.EffectStrength, "Интенсивность", 0f, 1f, .01f),
        new(TapeParameter.Softness, "Волны по краям", 0f, 1f, .01f),
        new(TapeParameter.ChromaBleed, "Сдвиг цвета", 0f, 1f, .01f),
        new(TapeParameter.TextureStrength, "Световые шлейфы", 0f, 1f, .01f),
        new(TapeParameter.HighlightProtection, "Защита дороги", 0f, 1f, .01f),
        new(null, "Скорость анимации", 0f, 1.5f, .01f)
    };

    private static readonly Control[] DetailControls =
    {
        new(TapeParameter.EffectStrength, "Резкость краёв", 0f, .6f, .01f)
    };

    private static readonly Control[] ClassicControls =
    {
        new(TapeParameter.EffectStrength, "Общая сила", 0f, 1f, .01f),
        new(TapeParameter.TapeStrength, "Сила VHS", 0f, 1f, .01f),
        new(TapeParameter.TextureStrength, "Шум в тенях", 0f, .6f, .01f),
        new(TapeParameter.TrackingStrength, "Сила помех снизу", 0f, 1f, .01f),
        new(TapeParameter.HighlightProtection, "Защита фар", 0f, 1f, .01f),
        new(TapeParameter.SignalWear, "Износ ленты", 0f, 1f, .01f)
    };

    private static readonly Color Panel = new(.062f, .078f, .098f, .98f);
    private static readonly Color Header = new(.095f, .111f, .135f, 1f);
    private static readonly Color Field = new(.114f, .133f, .16f, 1f);
    private static readonly Color Hover = new(.164f, .185f, .212f, 1f);
    private static readonly Color Stroke = new(.235f, .268f, .304f, 1f);
    private static readonly Color Caption = new(.95f, .955f, .96f, 1f);
    private static readonly Color Muted = new(.66f, .701f, .748f, 1f);
    private static readonly Color Disabled = new(.43f, .468f, .517f, 1f);
    private static readonly Color Accent = new(1f, .69f, .43f, 1f);
    private static readonly Color Selection = new(.23f, .16f, .114f, 1f);
    private static readonly Color SelectedCaption = new(.98f, .58f, .27f, 1f);

    private TapeFrameSettings options;
    private TapeEffect effect = TapeEffect.Studio;
    private TapePreset preset;
    private TapeStackPreset? stackPreset;
    private bool[] enabledEffects;
    private TapeEffect[] effectOrder = DefaultEffectOrder;
    private NativeDriveViewOptions driveOptions;
    private bool driveSelected;
    private bool protectHud;
    private bool garagePreview;
    private int driveTab;
    private int tab;
    private int heldSlider = -1;
    private int focusedSlider = -1;
    private bool changedInGesture;
    private GUIStyle normal;
    private GUIStyle bold;

    internal bool IsOpen { get; private set; }
#if NIGHT_TAPE_LAB
    internal int LastPaintedFrame { get; private set; } = -1;
#endif
    internal string CloseShortcut { get; set; } = "Delete";
    internal Action<TapeFrameSettings> SettingsChanged { get; set; }
    internal Action<bool> BottomVhsLinesChanged { get; set; }
    internal Action<bool> ProtectHudChanged { get; set; }
    internal Action<TapePreset> PresetSelected { get; set; }
    internal Action<TapeStackPreset> StackPresetSelected { get; set; }
    internal Action<TapeEffect> EffectSelected { get; set; }
    internal Action<TapeEffect, bool> EffectEnabledChanged { get; set; }
    internal Action<TapeEffect, int> EffectMoved { get; set; }
    internal Action<NativeDriveViewOptions> DriveOptionsChanged { get; set; }
    internal Action<float> ExtraChanged { get; set; }
    internal Action SaveRequested { get; set; }
    internal Action<bool> VisibilityChanged { get; set; }
    internal bool IsDriveSelected => driveSelected;
    internal bool IsAdjusting => changedInGesture;

    private bool HasTapeTabs => effect is TapeEffect.Camcorder or TapeEffect.Studio;
    private bool CanEdit => driveSelected
        ? driveTab==3 ? true : driveTab == 2 ? Weather?.Mode > 0 : driveTab == 0 && DriveOptionsChanged != null
        : (preset != TapePreset.Original || effect == TapeEffect.Detail) && SettingsChanged != null;
    private string[] PresetNames => effect == TapeEffect.Midnight ? MidnightNames : effect == TapeEffect.NightTrip ? TripPresetNames : TapePresetNames;
    private string[] TapeTabs => effect == TapeEffect.Camcorder ? CamcorderTabNames : TabNames;
    private float SlidersTop => driveSelected ? 230f : HasTapeTabs ? 188f : effect == TapeEffect.Detail ? 115f : 148f;

    private Control[] ActiveControls => driveSelected ? DriveControls : effect switch
    {
        TapeEffect.Midnight => MidnightControls,
        TapeEffect.NightTrip => TripControls,
        TapeEffect.Detail => DetailControls,
        TapeEffect.Classic => ClassicControls,
        _ => tab switch
        {
            0 => ColorControls,
            1 => TapeControls,
            3 => CamcorderControls,
            _ => GrainControls
        }
    };

    private Control[] DriveControls => driveTab==3 ? mpControls[mpPage] : driveTab == 2 ? Weather?.Mode switch
    {
        1 => weatherPage==0?RainControls:weatherPage==1?Details:Storm,
        2 => weatherPage==0?WinterControls:SnowDetails,
        _ => Array.Empty<Control>()
    } : driveTab == 0 ? (driveOptions.CockpitFovMode switch
    {
        1 => FixedCockpitControls,
        2 => OffsetCockpitControls,
        _ => ChaseControls
    }) : Array.Empty<Control>();

    internal void SetOptions(TapeFrameSettings settings, TapePreset selectedPreset, TapeEffect selectedEffect, bool[] enabledEffects)
    {
        if (effect != selectedEffect)
        {
            EndGesture();
            focusedSlider = -1;
            tab = 0;
        }
        options = settings;
        preset = selectedPreset;
        effect = selectedEffect;
        this.enabledEffects = enabledEffects;
        if (!CanEdit && heldSlider >= 0) EndGesture();
    }

    internal void SetGlobalOptions(bool protectHud, TapeEffect[] effectOrder)
    {
        this.protectHud = protectHud;
        this.effectOrder = effectOrder?.Length == DefaultEffectOrder.Length ? effectOrder : DefaultEffectOrder;
    }

    internal void SetDriveOptions(NativeDriveViewOptions options) => driveOptions = options;

    internal void SetStackPreset(TapeStackPreset? selected) => stackPreset = selected;

    internal void SetGaragePreview(bool enabled) => garagePreview = enabled;

    internal void Toggle() => SetVisible(!IsOpen);

    internal void SetVisible(bool open)
    {
        if (IsOpen == open) return;
        IsOpen = open;
        if (!open)
        {
            EndGesture();
            focusedSlider = -1;
        }
        VisibilityChanged?.Invoke(open);
    }

    // The output rectangle uses normalized top-left screen coordinates, matching OnGUI.
    internal bool TryGetPanelRectNormalized(out Rect normalized)
    {
        normalized = default;
        if (!IsOpen || options == null || !TryLayout(out var panel, out _)) return false;
        normalized = Normalize(panel);
        return true;
    }

    internal bool TryGetPreviewRectNormalized(out Rect normalized)
    {
        normalized = default;
        if (!IsOpen || !TryLayout(out var panel, out float scale) || !TryPreviewLayout(panel, scale, out var preview))
            return false;
        normalized = Normalize(preview);
        return true;
    }

    private static Rect Normalize(Rect rect) =>
        new(rect.x / Screen.width, rect.y / Screen.height, rect.width / Screen.width, rect.height / Screen.height);

    private bool TryPreviewLayout(Rect panel, float scale, out Rect preview)
    {
        preview = default;
        if (!garagePreview || (driveSelected&&!MountainSelected)) return false;
        float inset = MathF.Ceiling(18f * scale);
        float width = MathF.Floor(MathF.Min(panel.x - 2f * inset, 750f * scale));
        if (width < 80f) return false;
        float height = MathF.Floor(MathF.Min(width * .66f, Screen.height * .55f));
        float left = MathF.Floor(panel.x - inset - width);
        float top = MathF.Floor((Screen.height - height) * .54f);
        preview = new Rect(left, top, width, height);
        return true;
    }

    internal void Draw()
    {
        if (!IsOpen || options == null || !TryLayout(out var panel, out var scale)) return;
        var current = Event.current;
        if (current == null) return;
        if ((int)current.type != EventType.Repaint)
        {
            HandleInput(current, panel, scale);
            return;
        }

        var previousDepth = GUI.depth;
        var previousColor = GUI.color;
        var previousBackground = GUI.backgroundColor;
        try
        {
            GUI.depth = -6000;
            GUI.backgroundColor = Color.white;
            Paint(panel, scale, current.mousePosition);
#if NIGHT_TAPE_LAB
            LastPaintedFrame = Time.frameCount;
#endif
        }
        finally
        {
            GUI.color = previousColor;
            GUI.backgroundColor = previousBackground;
            GUI.depth = previousDepth;
        }
    }

    private bool TryLayout(out Rect panel, out float scale)
    {
        float width = Screen.width;
        float height = Screen.height;
        if (width < 320f || height < 250f)
        {
            panel = default;
            scale = 1f;
            return false;
        }

        float nominalHeight = BodyOffset + Math.Max(545f, SlidersTop + ActiveControls.Length * 36f + 48f);
        scale = MathF.Min(Math.Clamp(height / 850f, .65f, 1.65f),
            MathF.Min(width / 898f, height / (nominalHeight + 34f)));
        float margin = 17f * scale;
        float panelWidth = 864f * scale;
        panel = new Rect(width - margin - panelWidth, margin, panelWidth, nominalHeight * scale);
        return true;
    }

    private void Paint(Rect panel, float scale, Vector2 pointer)
    {
        if (TryPreviewLayout(panel, scale, out var preview))
        {
            float header = 27f * scale;
            var title = new Rect(preview.x - 1f, preview.y - header, preview.width + 2f, header);
            Fill(title, Header);
            Label(title, MountainSelected?(Mountain.enabled.Value && Mountain.grade.Value && Mountain.color[0].Value>0?"Mountain Pass  •  Цвет":"Mountain Pass  •  Оригинал"):"Предпросмотр VHS", 14f * scale, Caption, centered: true);
            Fill(new Rect(preview.x - 1f, preview.y, 1f, preview.height + 1f), Accent);
            Fill(new Rect(preview.xMax, preview.y, 1f, preview.height + 1f), Accent);
            Fill(new Rect(preview.x, preview.yMax, preview.width, 1f), Accent);
        }
        var settings = SettingsColumn(panel, scale);
        Fill(panel, Panel);
        Fill(new Rect(panel.x, panel.y, panel.width, 53f * scale), Header);
        Fill(new Rect(panel.x + 17f * scale, panel.y + 19f * scale, 4f * scale, 16f * scale), Accent);
        Label(new Rect(panel.x + 28f * scale, panel.y + 10f * scale, panel.width - 130f * scale, 34f * scale),
            "Night Tape Studio", 23f * scale, Caption, strong: true);
        var close = CloseButton(panel, scale);
        Button(close, $"{CloseShortcut} ×", false, Contains(close, pointer), scale);

        DrawStackPresets(panel, scale, pointer);
        DrawEffects(panel, scale, pointer);
        Fill(new Rect(settings.x - 13f * scale, settings.y + 65f * scale, 1f, settings.height - 82f * scale), Stroke);
        Label(new Rect(settings.x, settings.y + 63f * scale, settings.width, 25f * scale),
            driveSelected ? driveTab==3?"Mountain Pass":"Drive View" : EffectNames[(int)effect], 17f * scale, Caption, strong: true);

        if (driveSelected)
        {
            DrawDriveOptions(settings, scale, pointer);
        }
        else if (effect != TapeEffect.Detail)
        {
            string[] names = PresetNames;
            for (int i = 0; i < names.Length; i++)
            {
                var bounds = Choice(settings, scale, 96f, i, names.Length);
                Button(bounds, names[i], i == (int)preset, Contains(bounds, pointer), scale);
            }
        }

        if (!driveSelected && HasTapeTabs)
        {
            string[] tabs = TapeTabs;
            for (int i = 0; i < tabs.Length; i++)
            {
                var bounds = Choice(settings, scale, 137f, i, tabs.Length);
                Button(bounds, tabs[i], i == tab, Contains(bounds, pointer), scale);
            }
            Fill(new Rect(settings.x, settings.y + 173f * scale, settings.width, 1f), Stroke);
        }

        var controls = ActiveControls;
        for (int row = 0; row < controls.Length; row++)
            DrawSlider(settings, scale, row, controls[row], pointer);

        string note = driveSelected && driveTab==3 ? "F5   •   Сравнить с исходной картинкой при той же погоде" : driveSelected && driveTab == 2 ? "Харуна  •  Сцепление и физика штатные" :
            driveSelected ? (!driveOptions.Enabled ? "Drive View выключен." : string.Empty) :
            preset == TapePreset.Original ? "Оригинал выключает обработку этого эффекта." :
            !enabledEffects[(int)effect] ? "Изменение параметра включит эффект." :
            effect == TapeEffect.Detail ? string.Empty :
            preset == TapePreset.MyTape ? "Ручные настройки My Tape." : "Ручные правки сохраняются в My Tape.";
        if (note.Length > 0)
        {
            var footer = new Rect(settings.x, panel.yMax - 25f * scale, settings.width, 19f * scale);
            Label(footer, note, 13f * scale, Muted);
        }
    }

    private void DrawStackPresets(Rect panel, float scale, Vector2 pointer)
    {
        Label(new Rect(panel.x + 17f * scale, panel.y + 60f * scale, 136f * scale, 26f * scale),
            "Общий пресет", 14f * scale, Caption, strong: true);
        for (int i = 0; i < StackPresetNames.Length; i++)
        {
            var bounds = StackPresetButton(panel, scale, i);
            Button(bounds, StackPresetNames[i], stackPreset == (TapeStackPreset)i, Contains(bounds, pointer), scale);
        }
    }

    private void DrawEffects(Rect panel, float scale, Vector2 pointer)
    {
        Label(new Rect(panel.x + 17f * scale, panel.y + (BodyOffset + 64f) * scale, 165f * scale, 23f * scale),
            "Эффекты", 15f * scale, Muted, strong: true);

        for (int i = 0; i < effectOrder.Length; i++)
        {
            var layer = effectOrder[i];
            DrawEffectRow(EffectRow(panel, scale, i), EffectCheckbox(panel, scale, i), pointer, scale,
                EffectNames[(int)layer], enabledEffects[(int)layer], !driveSelected && effect == layer);
        }

        DrawOrderButton(panel, scale, pointer, -1, "↑  Выше");
        DrawOrderButton(panel, scale, pointer, 1, "↓  Ниже");
        DrawEffectRow(DriveEffectRow(panel, scale), DriveEffectCheckbox(panel, scale), pointer, scale,
            "Drive View", driveOptions.Enabled, driveSelected && driveTab!=3);
        var mp=MpRow(panel,scale);
        DrawEffectRow(mp,RowCheckbox(mp,scale),pointer,scale,"Mountain Pass   F5",Mountain.enabled.Value,driveSelected&&driveTab==3);

        var hud = ProtectHudButton(panel, scale);
        Fill(new Rect(hud.x, hud.y - 5f * scale, hud.width, 1f), Stroke);
        DrawToggleRow(hud, pointer, scale, "Защита HUD", protectHud);
        DrawToggleRow(BottomLinesButton(panel, scale), pointer, scale, "Рваные полосы VHS", options.BottomVhsLines);
    }

    private void DrawEffectRow(Rect row, Rect box, Vector2 pointer, float scale, string name, bool enabled, bool selected)
    {
        Fill(row, selected ? Selection : Contains(row, pointer) ? Hover : Field);
        DrawCheckbox(box, enabled, Contains(box, pointer), scale);
        Label(new Rect(box.xMax + 5f * scale, row.y, row.xMax - box.xMax - 7f * scale, row.height),
            name, 14f * scale, selected ? SelectedCaption : Caption, strong: selected);
    }

    private void DrawToggleRow(Rect row, Vector2 pointer, float scale, string name, bool state)
    {
        var box = RowCheckbox(row, scale);
        DrawCheckbox(box, state, Contains(row, pointer), scale);
        Label(new Rect(box.xMax + 5f * scale, row.y, row.xMax - box.xMax - 5f * scale, row.height), name, 14f * scale, Caption);
    }

    private void DrawOrderButton(Rect panel, float scale, Vector2 pointer, int direction, string name)
    {
        var bounds = EffectMoveButton(panel, scale, direction);
        if (CanMoveEffect(direction)) Button(bounds, name, false, Contains(bounds, pointer), scale);
        else Label(bounds, name, 13f * scale, Disabled, centered: true);
    }

    private void DrawDriveOptions(Rect settings, float scale, Vector2 pointer)
    {
        if(driveTab==3){
            for(int i=0;i<2;i++){
                var r=Choice(settings,scale,96f,i,2);
                Button(r,i==0?"Без Mountain Pass":"Mountain Pass вкл.",Mountain.enabled.Value==(i==1),Contains(r,pointer),scale);
            }
            for(int i=0;i<mpTabs.Length;i++){
                var r=Choice(settings,scale,146f,i,mpTabs.Length);
                Button(r,mpTabs[i],mpPage==i,Contains(r,pointer),scale);
            }
            DrawToggleRow(Choice(settings,scale,184f,0,1),pointer,scale,"Цветокоррекция Mountain Pass",Mountain.grade.Value);
            if(mpPage==5)for(int i=1;i<mpLabels.Length;i++)DrawToggleRow(MpFlag(settings,scale,i-1),pointer,scale,mpLabels[i],Mountain.flags[i].Value);
            return;
        }
        for (int i = 0; i < DriveTabNames.Length; i++)
        {
            var area = DriveTabButton(settings, scale, i);
            Button(area, DriveTabNames[i], driveTab == i, Contains(area, pointer), scale);
        }
        if (driveTab == 2)
        {
            for (int i = 0; i < Seasons.Length; i++)
            {
                var area = Choice(settings, scale, 146f, i, Seasons.Length);
                Button(area, Seasons[i], Weather?.Mode == i, Contains(area, pointer), scale);
            }
            if (Weather?.Mode>0)
            {
                for(int i=0;i<Pages;i++)
                {
                    var r=Choice(settings,scale,184f,i,Pages);
                    Button(r,i==0?"Основные":i==1?"Свет и детали":"Стекло, SSR, звук",weatherPage==i,Contains(r,pointer),scale);
                }
            }
            else Label(new Rect(settings.x,settings.y+188f*scale,settings.width,24f*scale),
                "Выбери дождь или зиму для настройки погоды",15f*scale,Muted);
            return;
        }
        if (driveTab == 0)
        {
            Label(new Rect(settings.x, settings.y + 137f * scale, settings.width, 23f * scale),
                "FOV от первого лица", 15f * scale, Caption);
            for (int i = 0; i < CockpitModes.Length; i++)
            {
                var area = CockpitModeButton(settings, scale, i);
                Button(area, CockpitModes[i], driveOptions.CockpitFovMode == i, Contains(area, pointer), scale);
            }
            DrawToggleRow(DriveGearButton(settings, scale), pointer, scale, "Передача в кокпите", driveOptions.CockpitGear);
            return;
        }
        for (int row = 0; row < GraphicsNames.Length; row++)
        {
            var area = GraphicsLine(settings, scale, row);
            var decrease = GraphicsArrow(area, scale, -1);
            var increase = GraphicsArrow(area, scale, 1);
            var valueBounds = new Rect(decrease.xMax, area.y, increase.x - decrease.xMax, area.height);
            int selected = ReadGraphicsChoice(row);
            string[] names = row == 0 ? RenderScaleNames : QualityNames;
            Label(new Rect(area.x, area.y, decrease.x - area.x - 8f * scale, area.height), GraphicsNames[row], 15f * scale, Caption);
            Label(valueBounds, names[selected], 14f * scale, Caption, centered: true);
            Button(decrease, "‹", false, Contains(decrease, pointer), scale);
            Button(increase, "›", false, Contains(increase, pointer), scale);
        }
    }

    private static void DrawCheckbox(Rect hit, bool selected, bool hovered, float scale)
    {
        float x = hit.x + (hit.width - 15f * scale) * .5f;
        float y = hit.y + (hit.height - 15f * scale) * .5f;
        Fill(new Rect(x, y, 15f * scale, 15f * scale), hovered ? Caption : Stroke);
        Fill(new Rect(x + scale, y + scale, 13f * scale, 13f * scale), Field);
        if (selected) Fill(new Rect(x + 3f * scale, y + 3f * scale, 9f * scale, 9f * scale), Accent);
    }

    private void DrawSlider(Rect settings, float scale, int row, Control control, Vector2 pointer)
    {
        var track = SliderTrack(settings, scale, row);
        var hit = SliderHit(track, scale);
        float value = Read(control, row);
        if (!float.IsFinite(value)) value = control.Minimum;
        float part = Math.Clamp((value - control.Minimum) / (control.Maximum - control.Minimum), 0f, 1f);
        float knob = track.x + track.width * part;
        bool active = CanEdit;
        bool focus = active && (heldSlider == row || focusedSlider == row || Contains(hit, pointer));
        Color color = active ? Caption : Disabled;
        Label(new Rect(settings.x, hit.y, track.x - settings.x - 9f * scale, hit.height), control.Label, 15f * scale, color);
        Fill(track, focus ? Hover : Field);
        if (part > 0f)
            Fill(new Rect(track.x, track.y, track.width * part, track.height), active ? Accent : Stroke);
        Fill(new Rect(knob - 2.4f * scale, track.y - 3.5f * scale, 4.8f * scale, track.height + 7f * scale),
            active ? focus ? Caption : Accent : Disabled);

        string format = control.Step >= 1f ? "0" : control.Step >= .1f ? "0.0" : "0.00";
        var digits = value.ToString(format, CultureInfo.CurrentCulture) + control.Unit;
        Label(new Rect(track.xMax + 9f * scale, hit.y, settings.xMax - track.xMax - 9f * scale, hit.height),
            digits, 15f * scale, focus ? Accent : color, right: true);
    }

    private void HandleInput(Event input, Rect panel, float scale)
    {
        int type = (int)input.type;
        var pointer = input.mousePosition;
        if (heldSlider >= 0 && (type == EventType.MouseDrag || (type == EventType.MouseUp && input.button == 0)))
        {
            SetFromPointer(heldSlider, panel, scale, pointer.x);
            if (type == EventType.MouseUp) EndGesture();
            input.Use();
            return;
        }
        if (type == EventType.KeyDown && focusedSlider >= 0 && CanEdit)
        {
            var key = (int)input.keyCode;
            if (key == KeyCode.LeftArrow || key == KeyCode.RightArrow)
            {
                StepSlider(focusedSlider, key == KeyCode.LeftArrow ? -1 : 1);
                input.Use();
            }
            return;
        }
        if (!Contains(panel, pointer)) return;

        int slider = FindSlider(pointer, panel, scale);
        if (type == EventType.ScrollWheel)
        {
            if (slider >= 0 && CanEdit)
            {
                focusedSlider = slider;
                StepSlider(slider, input.delta.y > 0f ? -1 : 1);
            }
            else if (driveSelected && driveTab == 1)
            {
                var settings = SettingsColumn(panel, scale);
                for (int i = 0; i < GraphicsNames.Length; i++)
                {
                    if (!Contains(GraphicsLine(settings, scale, i), pointer)) continue;
                    StepGraphics(i, input.delta.y > 0f ? -1 : 1);
                    break;
                }
            }
            input.Use();
            return;
        }
        if (type != EventType.MouseDown || input.button != 0) return;
        input.Use();
        HandleClick(pointer, panel, scale, slider);
    }

    private void HandleClick(Vector2 pointer, Rect panel, float scale, int slider)
    {
        if (Contains(CloseButton(panel, scale), pointer))
        {
            SetVisible(false);
            return;
        }
        for (int i = 0; i < StackPresetNames.Length; i++)
        {
            if (!Contains(StackPresetButton(panel, scale, i), pointer)) continue;
            ClearSliderFocus();
            driveSelected = false;
            StackPresetSelected?.Invoke((TapeStackPreset)i);
            return;
        }
        for (int i = 0; i < effectOrder.Length; i++)
        {
            if (!Contains(EffectRow(panel, scale, i), pointer)) continue;
            ClearSliderFocus();
            var layer = effectOrder[i];
            if (Contains(EffectCheckbox(panel, scale, i), pointer))
                EffectEnabledChanged?.Invoke(layer, !enabledEffects[(int)layer]);
            else
            {
                driveSelected = false;
                if (layer != effect) EffectSelected?.Invoke(layer);
            }
            return;
        }
        if (Contains(EffectMoveButton(panel, scale, -1), pointer))
        {
            if (CanMoveEffect(-1)) EffectMoved?.Invoke(effect, -1);
            return;
        }
        if (Contains(EffectMoveButton(panel, scale, 1), pointer))
        {
            if (CanMoveEffect(1)) EffectMoved?.Invoke(effect, 1);
            return;
        }
        if(Contains(MpRow(panel,scale),pointer)){
            ClearSliderFocus();driveSelected=true;driveTab=3;
            if(Contains(RowCheckbox(MpRow(panel,scale),scale),pointer))ToggleMountain();
            return;
        }
        if (Contains(DriveEffectRow(panel, scale), pointer))
        {
            ClearSliderFocus();
            driveSelected = true;
            if(driveTab==3)driveTab=0;
            if (Contains(DriveEffectCheckbox(panel, scale), pointer))
                DriveOptionsChanged?.Invoke(driveOptions with { Enabled = !driveOptions.Enabled });
            return;
        }
        if (Contains(ProtectHudButton(panel, scale), pointer))
        {
            ClearSliderFocus();
            ProtectHudChanged?.Invoke(!protectHud);
            return;
        }
        if (Contains(BottomLinesButton(panel, scale), pointer))
        {
            ClearSliderFocus();
            BottomVhsLinesChanged?.Invoke(!options.BottomVhsLines);
            return;
        }

        var settings = SettingsColumn(panel, scale);
        if (driveSelected)
        {
            if (HandleDriveClick(pointer, settings, scale)) return;
        }
        else if (effect != TapeEffect.Detail)
        {
            int count = PresetNames.Length;
            for (int i = 0; i < count; i++)
            {
                if (!Contains(Choice(settings, scale, 96f, i, count), pointer)) continue;
                ClearSliderFocus();
                if (i != (int)preset) PresetSelected?.Invoke((TapePreset)i);
                return;
            }
        }
        if (!driveSelected && HasTapeTabs)
        {
            int count = TapeTabs.Length;
            for (int i = 0; i < count; i++)
            {
                if (!Contains(Choice(settings, scale, 137f, i, count), pointer)) continue;
                ClearSliderFocus();
                tab = i;
                return;
            }
        }
        if (slider < 0 || !CanEdit) return;
        focusedSlider = heldSlider = slider;
        SetFromPointer(slider, panel, scale, pointer.x);
    }

    private bool HandleDriveClick(Vector2 pointer, Rect settings, float scale)
    {
        if(driveTab==3){
            for(int i=0;i<2;i++)if(Contains(Choice(settings,scale,96f,i,2),pointer)){
                ClearSliderFocus();if(Mountain.enabled.Value!=(i==1))ToggleMountain();return true;}
            for(int i=0;i<mpTabs.Length;i++)if(Contains(Choice(settings,scale,146f,i,mpTabs.Length),pointer)){
                ClearSliderFocus();mpPage=i;return true;}
            for(int i=0;i<(mpPage==5?mpLabels.Length:1);i++)
                if(Contains(i==0?Choice(settings,scale,184f,0,1):MpFlag(settings,scale,i-1),pointer)){
                    ClearSliderFocus();var flag=Mountain.flags[i];flag.Value=!flag.Value;MountainChanged(i!=0);return true;}
            return false;
        }
        for (int i = 0; i < DriveTabNames.Length; i++)
        {
            if (!Contains(DriveTabButton(settings, scale, i), pointer)) continue;
            ClearSliderFocus();
            driveTab = i;
            return true;
        }
        if (driveTab == 2)
        {
            for (int i = 0; i < Seasons.Length; i++)
            {
                if (!Contains(Choice(settings, scale, 146f, i, Seasons.Length), pointer)) continue;
                ClearSliderFocus();
                weatherPage=0;
                Weather?.Select(i);
                return true;
            }
            if(Weather?.Mode>0)
                for(int i=0;i<Pages;i++)
                {
                    if(!Contains(Choice(settings,scale,184f,i,Pages),pointer))continue;
                    ClearSliderFocus();
                    weatherPage=i;
                    return true;
                }
            return false;
        }
        if (driveTab == 0)
        {
            for (int i = 0; i < CockpitModes.Length; i++)
            {
                if (!Contains(CockpitModeButton(settings, scale, i), pointer)) continue;
                ClearSliderFocus();
                if (driveOptions.CockpitFovMode != i)
                    DriveOptionsChanged?.Invoke(driveOptions with { CockpitFovMode = i });
                return true;
            }
            if (!Contains(DriveGearButton(settings, scale), pointer)) return false;
            ClearSliderFocus();
            DriveOptionsChanged?.Invoke(driveOptions with { CockpitGear = !driveOptions.CockpitGear });
            return true;
        }
        for (int i = 0; i < GraphicsNames.Length; i++)
        {
            var area = GraphicsLine(settings, scale, i);
            if (Contains(GraphicsArrow(area, scale, -1), pointer))
            {
                StepGraphics(i, -1);
                return true;
            }
            if (Contains(GraphicsArrow(area, scale, 1), pointer))
            {
                StepGraphics(i, 1);
                return true;
            }
        }
        return false;
    }

    private bool CanMoveEffect(int direction)
    {
        if (driveSelected || EffectMoved == null) return false;
        int position = Array.IndexOf(effectOrder, effect);
        int destination = position + direction;
        return position >= 0 && destination >= 0 && destination < effectOrder.Length;
    }

    private int ReadGraphicsChoice(int row) => row switch
    {
        0 => Math.Max(0, Array.IndexOf(RenderScales, driveOptions.RenderScale)),
        1 => Math.Clamp(driveOptions.Shadows, 0, 4),
        2 => Math.Clamp(driveOptions.Reflections, 0, 3),
        _ => Math.Clamp(driveOptions.AmbientOcclusion, 0, 4)
    };

    private void StepGraphics(int row, int direction)
    {
        ClearSliderFocus();
        int previous = ReadGraphicsChoice(row);
        int max = row == 0 ? RenderScales.Length - 1 : row == 2 ? 3 : 4;
        int index = Math.Clamp(previous + direction, 0, max);
        if (index == previous) return;
        var adjusted = row switch
        {
            0 => driveOptions with { RenderScale = RenderScales[index] },
            1 => driveOptions with { Shadows = index },
            2 => driveOptions with { Reflections = index },
            _ => driveOptions with { AmbientOcclusion = index }
        };
        DriveOptionsChanged?.Invoke(adjusted);
    }

    private int FindSlider(Vector2 pointer, Rect panel, float scale)
    {
        var settings = SettingsColumn(panel, scale);
        int count = ActiveControls.Length;
        for (int row = 0; row < count; row++)
            if (Contains(SliderHit(SliderTrack(settings, scale, row), scale), pointer)) return row;
        return -1;
    }

    private float Read(Control control, int row)
    {
        if (!driveSelected) return control.Key is TapeParameter key ? options[key] : options.Extra;
        if(driveTab==3)return mpPage==5?(row==0?Mountain.dry:Mountain.snow).Value*100:Mountain.color[mpOffset[mpPage]+row].Value;
        if (driveTab == 2) return Weather.Read(WeatherRow(row));
        if (row != 0 || driveOptions.CockpitFovMode == 0) return driveOptions.ChaseOffset;
        return driveOptions.CockpitFovMode == 1 ? driveOptions.FixedCockpit : driveOptions.CockpitOffset;
    }

    private void SetFromPointer(int row, Rect panel, float scale, float x)
    {
        var track = SliderTrack(SettingsColumn(panel, scale), scale, row);
        var control = ActiveControls[row];
        float part = Math.Clamp((x - track.x) / track.width, 0f, 1f);
        Apply(control, row, control.Minimum + (control.Maximum - control.Minimum) * part);
    }

    private void StepSlider(int row, int direction)
    {
        var control = ActiveControls[row];
        Apply(control, row, Read(control, row) + control.Step * direction);
        EndGesture();
    }

    private void Apply(Control control, int row, float value)
    {
        if (!float.IsFinite(value)) value = control.Minimum;
        float steps = MathF.Round((value - control.Minimum) / control.Step, MidpointRounding.AwayFromZero);
        float stepValue = Math.Clamp(control.Minimum + steps * control.Step, control.Minimum, control.Maximum);
        if (MathF.Abs(stepValue - Read(control, row)) <= control.Step * .01f) return;
        changedInGesture = true;
        if(driveSelected&&driveTab==3){
            if(mpPage==5)(row==0?Mountain.dry:Mountain.snow).Value=stepValue*.01f;
            else Mountain.color[mpOffset[mpPage]+row].Value=stepValue;
            MountainChanged(mpPage==5);
        }
        else if (driveSelected && driveTab == 2)
            Weather.Adjust(WeatherRow(row), (int)stepValue);
        else if (driveSelected)
        {
            var adjusted = row != 0 || driveOptions.CockpitFovMode == 0 ? driveOptions with { ChaseOffset = stepValue } :
                driveOptions.CockpitFovMode == 1 ? driveOptions with { FixedCockpit = stepValue } :
                driveOptions with { CockpitOffset = stepValue };
            DriveOptionsChanged?.Invoke(adjusted);
        }
        else if (control.Key is TapeParameter key)
            SettingsChanged?.Invoke(options.With(key, stepValue));
        else
            ExtraChanged?.Invoke(stepValue);
    }

    private void EndGesture()
    {
        heldSlider = -1;
        if (!changedInGesture) return;
        changedInGesture = false;
        SaveRequested?.Invoke();
    }

    private void ClearSliderFocus()
    {
        EndGesture();
        focusedSlider = -1;
    }

    private static Rect CloseButton(Rect panel, float scale) => new(panel.xMax - 93f * scale, panel.y + 14f * scale, 76f * scale, 26f * scale);

    private static Rect StackPresetButton(Rect panel, float scale, int index)
    {
        var row = new Rect(panel.x + 158f * scale, panel.y, panel.width - 175f * scale, panel.height);
        return Choice(row, scale, 60f, index, StackPresetNames.Length);
    }

    private static Rect EffectRow(Rect panel, float scale, int index) =>
        new(panel.x + 17f * scale, panel.y + (BodyOffset + 94f + index * 29f) * scale, 208f * scale, 27f * scale);

    private static Rect RowCheckbox(Rect row, float scale) => new(row.x, row.y, 29f * scale, row.height);

    private static Rect EffectCheckbox(Rect panel, float scale, int index) => RowCheckbox(EffectRow(panel, scale, index), scale);

    private static Rect EffectMoveButton(Rect panel, float scale, int direction) =>
        new(panel.x + (direction < 0 ? 17f : 123f) * scale, panel.y + (BodyOffset + 274f) * scale, 102f * scale, 26f * scale);

    private static Rect DriveEffectRow(Rect panel, float scale) =>
        new(panel.x + 17f * scale, panel.y + (BodyOffset + 310f) * scale, 208f * scale, 30f * scale);

    private static Rect DriveEffectCheckbox(Rect panel, float scale) => RowCheckbox(DriveEffectRow(panel, scale), scale);

    private static Rect ProtectHudButton(Rect panel, float scale) =>
        new(panel.x + 17f * scale, panel.y + (BodyOffset + 353f) * scale, 208f * scale, 29f * scale);

    private static Rect BottomLinesButton(Rect panel, float scale) =>
        new(panel.x + 17f * scale, panel.y + (BodyOffset + 384f) * scale, 208f * scale, 29f * scale);

    private static Rect SettingsColumn(Rect panel, float scale) =>
        new(panel.x + 251f * scale, panel.y + BodyOffset * scale, panel.width - 268f * scale, panel.height - BodyOffset * scale);

    private static Rect DriveTabButton(Rect settings, float scale, int index) =>
        Choice(settings, scale, 96f, index, DriveTabNames.Length);

    private static Rect CockpitModeButton(Rect settings, float scale, int index) =>
        Choice(settings, scale, 165f, index, CockpitModes.Length);

    private static Rect DriveGearButton(Rect settings, float scale) =>
        new(settings.x, settings.y + 322f * scale, settings.width, 28f * scale);

    private static Rect GraphicsLine(Rect settings, float scale, int row) =>
        new(settings.x, settings.y + (144f + row * 43f) * scale, settings.width, 28f * scale);

    private static Rect GraphicsArrow(Rect row, float scale, int direction) =>
        new(row.xMax - (direction < 0 ? 178f : 30f) * scale, row.y, 30f * scale, row.height);

    private static Rect Choice(Rect settings, float scale, float y, int index, int count)
    {
        float gap = 5f * scale;
        float width = (settings.width - gap * (count - 1)) / count;
        return new Rect(settings.x + index * (width + gap), settings.y + y * scale, width, 26f * scale);
    }

    private Rect SliderTrack(Rect settings, float scale, int row) =>
        new(settings.x + 211f * scale, settings.y + (SlidersTop + row * 36f) * scale, settings.width - 282f * scale, 5f * scale);

    private static Rect SliderHit(Rect track, float scale) => new(track.x - 7f * scale, track.y - 11f * scale,
        track.width + 14f * scale, track.height + 22f * scale);

    private static bool Contains(Rect box, Vector2 position) => position.x >= box.x && position.y >= box.y &&
        position.x <= box.xMax && position.y <= box.yMax;

    private void Button(Rect bounds, string text, bool selected, bool hovered, float scale)
    {
        Fill(bounds, selected ? Selection : hovered ? Hover : Field);
        if (selected) Fill(new Rect(bounds.x, bounds.yMax - 1.5f * scale, bounds.width, 1.5f * scale), Accent);
        Label(bounds, text, 13f * scale, selected ? SelectedCaption : Caption, strong: selected, centered: true);
    }

    private void Label(Rect bounds, string text, float size, Color color, bool strong = false, bool centered = false, bool right = false)
    {
        var style = strong
            ? bold ??= new GUIStyle(GUI.skin.label) { fontStyle = (FontStyle)FontStyle.Bold }
            : normal ??= new GUIStyle(GUI.skin.label);
        style.wordWrap=false;
        style.clipping=(TextClipping)TextClipping.Clip;
        style.fontSize = Math.Max(7, (int)MathF.Round(size));
        style.alignment = (TextAnchor)(centered ? TextAnchor.MiddleCenter : right ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft);
        GUI.color = color;
        GUI.Label(bounds, text, style);
    }

    private static void Fill(Rect bounds, Color color) => KotoMapGui.Fill(bounds, color);
}

