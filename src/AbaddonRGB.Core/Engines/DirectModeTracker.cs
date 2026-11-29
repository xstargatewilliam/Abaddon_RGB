/*
 * Abaddon RGB
 * SPDX-License-Identifier: GPL-3.0-or-later
 */
namespace AbaddonRGB.Core.Engines;

/// <summary>
/// Lembra quando cada peça foi colocada no modo direto (o que aceita cor por LED).
/// </summary>
/// <remarks>
/// A peça pode sair desse modo sem avisar: ao voltar da suspensão, quando o OpenRGB reinicia
/// o controlador ou quando a ordem das peças muda. Nesses casos as cores enviadas são aceitas
/// pelo OpenRGB, mas a peça as ignora. Por isso o modo é reenviado:
/// - quando a peça muda de posição ou de identidade (a chave inclui as duas);
/// - quando passou <see cref="RefreshMs"/> desde o último envio do modo;
/// - quando alguém chama <see cref="Forget"/> (cor aplicada pela pessoa, PC voltou da suspensão).
/// Não é seguro para várias threads: quem usa segura a trava do motor.
/// </remarks>
public sealed class DirectModeTracker
{
    /// <summary>De quanto em quanto tempo o modo direto é reafirmado.</summary>
    public const int RefreshMs = 60_000;

    private readonly Dictionary<string, long> _setAt = new(StringComparer.Ordinal);

    private static string Key(int index, string stableId) => index + "|" + stableId;

    /// <summary>True se é preciso (re)enviar o modo direto antes das cores.</summary>
    public bool NeedsSet(int index, string stableId, long now) =>
        !_setAt.TryGetValue(Key(index, stableId), out var at) || now - at >= RefreshMs;

    public void MarkSet(int index, string stableId, long now) => _setAt[Key(index, stableId)] = now;

    /// <summary>Esquece tudo: o próximo envio a cada peça reafirma o modo.</summary>
    public void Forget() => _setAt.Clear();
}
