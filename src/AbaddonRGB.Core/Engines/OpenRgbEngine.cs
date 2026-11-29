using OpenRGB.NET;

namespace AbaddonRGB.Core.Engines;

/// <summary>Motor que usa o servidor SDK do OpenRGB para falar com o hardware.</summary>
public sealed class OpenRgbEngine : ILightingEngine
{
    public const string EngineId = "openrgb";

    private readonly Func<(string Host, int Port)> _endpoint;
    private readonly DirectModeTracker _directMode = new();
    private OpenRgbClient? _client;

    // True quando o OpenRGB avisou que a lista de peças mudou (peça ligada/desligada).
    // Os índices podem ter mudado: até redetectar, nada é enviado, senão um quadro feito
    // para uma peça rápida (teclado) poderia cair numa lenta (placa) e travá-la.
    private volatile bool _listChanged;

    /// <summary>True se o OpenRGB avisou que as peças mudaram e ainda não houve redetecção.</summary>
    public bool NeedsRedetect => _listChanged;

    public OpenRgbEngine(Func<(string Host, int Port)> endpoint) => _endpoint = endpoint;

    public string Id => EngineId;
    public string DisplayName => "OpenRGB";
    public bool IsConnected => _client?.Connected == true;

    public bool TryConnect(out string? error)
    {
        error = null;
        if (IsConnected) return true;

        Disconnect();
        try
        {
            var (host, port) = _endpoint();
            _client = new OpenRgbClient(host, port, name: "Abaddon RGB", autoConnect: true, timeoutMs: 2000);
            WatchDeviceList(_client);
            return _client.Connected;
        }
        catch (Exception ex)
        {
            Disconnect();
            error = ex.Message;
            return false;
        }
    }

    public IReadOnlyList<LightDevice> GetDevices()
    {
        if (_client is null) return Array.Empty<LightDevice>();
        try
        {
            _listChanged = false;
            // Índices podem mudar após reiniciar o OpenRGB: nunca são a identidade da peça.
            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            return _client.GetAllControllerData()
                .Select(d =>
                {
                    var zones = d.Zones.Select(z => new LightZone(z.Name, (int)z.LedCount)).ToArray();
                    // O SDK fornece esses metadados conforme o dispositivo/protocolo.
                    // Reflection mantém a leitura compatível com versões do modelo OpenRGB.NET.
                    static string? Field(object obj, string name) =>
                        obj.GetType().GetProperty(name)?.GetValue(obj)?.ToString();
                    var id = DeviceIdentity.Create(d.Name, Field(d, "Vendor"),
                        Field(d, "Serial"), Field(d, "Location"), d.Leds.Length, zones);
                    occurrences.TryGetValue(id, out var occurrence);
                    occurrences[id] = occurrence + 1;
                    if (occurrence > 0) id += "-" + (occurrence + 1);
                    return new LightDevice(EngineId, d.Index, d.Name, zones, d.Leds.Length, id, Field(d, "Location") ?? "");
                })
                .ToArray();
        }
        catch
        {
            Disconnect();
            throw;
        }
    }

    public void SetColors(LightDevice device, IReadOnlyList<RgbColor> colors)
    {
        if (_client is null || !_client.Connected)
            throw new InvalidOperationException("Não há conexão com o OpenRGB.");
        if (colors.Count == 0) return;
        if (_listChanged)
            throw new InvalidOperationException("A lista de peças do OpenRGB mudou; aguardando redetectar.");

        try
        {
            // Coloca a peça no modo que aceita cor por LED. A peça pode sair desse modo sozinha
            // (suspensão, OpenRGB reiniciando o controlador): veja DirectModeTracker.
            var now = Environment.TickCount64;
            if (_directMode.NeedsSet(device.Index, device.StableId, now))
            {
                _client.SetCustomMode(device.Index);
                _directMode.MarkSet(device.Index, device.StableId, now);
            }

            var buffer = new Color[colors.Count];
            for (var i = 0; i < buffer.Length; i++)
                buffer[i] = new Color(colors[i].R, colors[i].G, colors[i].B);

            _client.UpdateLeds(device.Index, buffer);
        }
        catch
        {
            if (_client?.Connected != true) Disconnect();
            throw;
        }
    }

    /// <summary>Assina o aviso "lista de peças mudou" que o servidor do OpenRGB manda.</summary>
    private void WatchDeviceList(OpenRgbClient client) => client.DeviceListUpdated += OnDeviceListUpdated;

    private void OnDeviceListUpdated(object? sender, EventArgs e) => _listChanged = true;

    private void Disconnect()
    {
        try { _client?.Dispose(); } catch { }
        _client = null;
        _directMode.Forget();
    }

    /// <summary>O próximo envio a cada peça volta a colocá-la no modo direto. Chamar com a trava do motor.</summary>
    public void ReassertDirectMode() => _directMode.Forget();

    public void Dispose() => Disconnect();
}
