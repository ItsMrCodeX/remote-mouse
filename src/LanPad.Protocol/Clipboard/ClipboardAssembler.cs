using System.Text;
using LanPad.Protocol.Messages;

namespace LanPad.Protocol.Clipboard;

/// <summary>
/// Une los trozos de portapapeles. TCP conserva el orden; un trozo repetido se ignora
/// y un salto de número se considera protocolo inválido.
/// </summary>
public sealed class ClipboardAssembler(int maxCharacters = 4_000_000)
{
    private readonly StringBuilder _builder = new();
    private int _expectedPart;

    public string? Add(ClipboardMessage message)
    {
        if (message.Part < _expectedPart)
        {
            return null;
        }

        if (message.Part > _expectedPart)
        {
            throw new ProtocolViolationException(
                $"Llegó la parte {message.Part} del portapapeles y se esperaba {_expectedPart}.");
        }

        _builder.Append(message.Text ?? string.Empty);
        if (_builder.Length > maxCharacters)
        {
            Reset();
            throw new ProtocolViolationException("El portapapeles supera el tamaño máximo permitido.");
        }

        _expectedPart++;
        if (!message.Last)
        {
            return null;
        }

        var result = _builder.ToString();
        Reset();
        return result;
    }

    public void Reset()
    {
        _builder.Clear();
        _expectedPart = 0;
    }
}
