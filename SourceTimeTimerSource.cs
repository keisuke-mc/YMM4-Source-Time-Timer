using System.Globalization;
using System.Reflection;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.Mathematics;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Player.Video;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using static Vortice.DirectWrite.DWrite;
using MediaColor = System.Windows.Media.Color;

namespace YMM4SourceTimeTimer;

internal sealed class SourceTimeTimerSource : IShapeSource
{
    private readonly IGraphicsDevicesAndContext _devices;
    private readonly SourceTimeTimerParameter _parameter;
    private readonly IDWriteFactory _writeFactory;
    private ID2D1CommandList? _commandList;
    private ID2D1SolidColorBrush? _brush;
    private MediaColor _brushColor;
    private VideoItem? _cachedVideo;
    private Func<TimeSpan, int, int, TimeSpan, TimeSpan, TimeSpan>? _getSourceTime;
    private bool _hasLastValue;
    private double _lastSourceSeconds;
    private string? _lastText;
    private string? _lastFont;
    private float _lastFontSize;
    private MediaColor _lastColor;
    private bool _disposed;

    public ID2D1Image Output =>
        _commandList ?? throw new InvalidOperationException("Updateが呼び出される前に図形出力が要求されました。");

    public SourceTimeTimerSource(IGraphicsDevicesAndContext devices, SourceTimeTimerParameter parameter)
    {
        _devices = devices;
        _parameter = parameter;
        _writeFactory = DWriteCreateFactory<IDWriteFactory>();
    }

    public void Update(TimelineItemSourceDescription description)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var fps = description.FPS;
        if (fps <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(description), "YMM4から有効なFPSが渡されませんでした。");
        }

        var itemFrame = description.ItemPosition.Frame;
        var itemLength = description.ItemDuration.Frame;
        var offsetSeconds = _parameter.OffsetSeconds.GetValue(itemFrame, itemLength, fps);
        var decimalPlaces = Math.Clamp((int)Math.Round(_parameter.DecimalPlaces.GetValue(itemFrame, itemLength, fps)), 0, 3);
        var fontSize = (float)Math.Clamp(_parameter.FontSize.GetValue(itemFrame, itemLength, fps), 1, 1000);
        var font = _parameter.Font;
        var color = _parameter.Color;

        var hasVideo = !_parameter.VideoLinkEnabled ||
            TryGetVideoSeconds(description, fps, itemFrame, itemLength, out _lastSourceSeconds);

        if (!_parameter.VideoLinkEnabled)
        {
            _lastSourceSeconds = description.ItemPosition.Time.TotalSeconds;
            _hasLastValue = true;
        }
        else if (hasVideo)
        {
            _hasLastValue = true;
        }

        var text = hasVideo
            ? FormatTime(_lastSourceSeconds + offsetSeconds, _parameter.DisplayFormat, decimalPlaces)
            : _parameter.MissingBehavior switch
            {
                MissingVideoBehavior.KeepLastValue => FormatTime(
                    (_hasLastValue ? _lastSourceSeconds : 0) + offsetSeconds,
                    _parameter.DisplayFormat,
                    decimalPlaces),
                MissingVideoBehavior.Hide => string.Empty,
                MissingVideoBehavior.ResetToZero => FormatTime(
                    offsetSeconds,
                    _parameter.DisplayFormat,
                    decimalPlaces),
                _ => throw new ArgumentOutOfRangeException(nameof(_parameter.MissingBehavior)),
            };

        if (_commandList is not null &&
            text == _lastText &&
            font == _lastFont &&
            fontSize == _lastFontSize &&
            color == _lastColor)
        {
            return;
        }

        DrawText(text, font, fontSize, color);
        _lastText = text;
        _lastFont = font;
        _lastFontSize = fontSize;
        _lastColor = color;
    }

    private bool TryGetVideoSeconds(
        TimelineItemSourceDescription description,
        int fps,
        int itemFrame,
        int itemLength,
        out double seconds)
    {
        seconds = 0;
        var sceneInfo = description.Scenes.FirstOrDefault(candidate => candidate.ID == description.SceneId);
        if (sceneInfo is not Scene scene)
        {
            throw new InvalidOperationException(
                $"現在のシーン ({description.SceneId}) をYMM4のプロジェクトシーンとして取得できませんでした。");
        }

        var timelineFrame = description.TimelinePosition.Frame;
        var videos = scene.Timeline.Items
            .OfType<VideoItem>()
            .Where(video => video.Frame <= timelineFrame && timelineFrame < video.Frame + video.Length)
            .ToArray();

        if (videos.Length == 0)
        {
            ClearRateCache();
            return false;
        }

        var requestedLayer = (int)Math.Round(_parameter.ReferenceLayer.GetValue(itemFrame, itemLength, fps));
        var targetLayer = ResolveVideoLayer(videos.Select(video => video.Layer), description.Layer, requestedLayer);

        if (targetLayer is null)
        {
            ClearRateCache();
            return false;
        }

        var video = videos
            .Where(candidate => candidate.Layer == targetLayer.Value)
            .OrderBy(candidate => candidate.IsAlwaysOnTop)
            .ThenBy(candidate => candidate.Z.GetValue(timelineFrame - candidate.Frame, candidate.Length, fps))
            .ThenBy(candidate => candidate.Frame)
            .LastOrDefault();

        if (video is null)
        {
            ClearRateCache();
            return false;
        }

        var videoLength = video.Length;
        var relativeFrame = Math.Clamp(timelineFrame - video.Frame, 0, videoLength);
        var itemTime = TimeSpan.FromSeconds((double)relativeFrame / fps);
        seconds = GetVideoSourceTime(video, itemTime, videoLength, fps).TotalSeconds;
        return true;
    }

    private TimeSpan GetVideoSourceTime(VideoItem video, TimeSpan itemTime, int videoLength, int fps)
    {
        if (!ReferenceEquals(_cachedVideo, video) || _getSourceTime is null)
        {
            ClearRateCache();

            var property = FindPropertyInHierarchy(typeof(VideoItem), "PlaybackRateMap")
                ?? throw new NotSupportedException("YMM4の動画再生位置APIが見つかりません。");
            var playbackRateMap = property.GetValue(video)
                ?? throw new InvalidOperationException("YMM4の動画再生位置マップを取得できません。");
            var method = playbackRateMap.GetType().GetMethod(
                "GetSourceTime",
                [typeof(TimeSpan), typeof(int), typeof(int), typeof(TimeSpan), typeof(TimeSpan)])
                ?? throw new NotSupportedException("YMM4の動画再生位置変換APIが見つかりません。");

            _getSourceTime = (Func<TimeSpan, int, int, TimeSpan, TimeSpan, TimeSpan>)method.CreateDelegate(
                typeof(Func<TimeSpan, int, int, TimeSpan, TimeSpan, TimeSpan>),
                playbackRateMap);
            _cachedVideo = video;
        }

        return _getSourceTime(itemTime, videoLength, fps, video.ContentOffset, video.ContentLength);
    }

    private static PropertyInfo? FindPropertyInHierarchy(Type type, string propertyName)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var property = current.GetProperty(
                propertyName,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (property is not null)
            {
                return property;
            }
        }

        return null;
    }

    private static int? ResolveVideoLayer(IEnumerable<int> videoLayers, int timerLayer, int requestedLayer)
    {
        if (requestedLayer > 0)
        {
            return requestedLayer - 1;
        }

        return videoLayers
            .Where(layer => layer < timerLayer)
            .Select(layer => (int?)layer)
            .Max();
    }

    private void ClearRateCache()
    {
        _cachedVideo = null;
        _getSourceTime = null;
    }

    private void DrawText(string text, string font, float fontSize, MediaColor color)
    {
        var deviceContext = _devices.DeviceContext;

        if (_brush is null || _brushColor != color)
        {
            _brush?.Dispose();
            _brush = deviceContext.CreateSolidColorBrush(new Color4(
                color.R / 255f,
                color.G / 255f,
                color.B / 255f,
                color.A / 255f));
            _brushColor = color;
        }

        using var textFormat = _writeFactory.CreateTextFormat(
            string.IsNullOrWhiteSpace(font) ? "Meiryo" : font,
            FontWeight.Normal,
            FontStyle.Normal,
            FontStretch.Normal,
            fontSize);
        textFormat.WordWrapping = WordWrapping.NoWrap;

        using var textLayout = _writeFactory.CreateTextLayout(text, textFormat, 32768, fontSize * 4);

        _commandList?.Dispose();
        _commandList = deviceContext.CreateCommandList();
        deviceContext.Target = _commandList;
        var isDrawing = false;
        try
        {
            deviceContext.BeginDraw();
            isDrawing = true;
            deviceContext.Clear(null);

            if (text.Length > 0)
            {
                var metrics = textLayout.Metrics;
                deviceContext.DrawTextLayout(
                    new System.Numerics.Vector2(-metrics.Width / 2, -metrics.Height / 2),
                    textLayout,
                    _brush);
            }
        }
        finally
        {
            try
            {
                if (isDrawing)
                {
                    deviceContext.EndDraw();
                }
            }
            finally
            {
                deviceContext.Target = null;
            }
        }

        _commandList.Close();
    }

    private static string FormatTime(double seconds, TimerDisplayFormat format, int decimalPlaces)
    {
        if (!double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), "表示時間は有限値である必要があります。");
        }

        var negative = seconds < 0;
        var scale = Math.Pow(10, decimalPlaces);
        var roundedSeconds = Math.Round(Math.Abs(seconds) * scale, MidpointRounding.AwayFromZero) / scale;
        var wholeSeconds = Math.Floor(roundedSeconds);
        var fraction = roundedSeconds - wholeSeconds;
        var fractionText = decimalPlaces == 0
            ? string.Empty
            : fraction.ToString($"F{decimalPlaces}", CultureInfo.InvariantCulture)[1..];

        var secondsText = (wholeSeconds % 60).ToString("00", CultureInfo.InvariantCulture) + fractionText;
        var body = format switch
        {
            TimerDisplayFormat.Seconds =>
                wholeSeconds.ToString("0", CultureInfo.InvariantCulture) + fractionText,
            TimerDisplayFormat.MinutesSeconds =>
                $"{Math.Floor(wholeSeconds / 60):00}:{secondsText}",
            TimerDisplayFormat.HoursMinutesSeconds =>
                $"{Math.Floor(wholeSeconds / 3600):00}:{Math.Floor(wholeSeconds / 60) % 60:00}:{secondsText}",
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        };

        return negative ? $"-{body}" : body;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ClearRateCache();
        _commandList?.Dispose();
        _brush?.Dispose();
        _writeFactory.Dispose();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
