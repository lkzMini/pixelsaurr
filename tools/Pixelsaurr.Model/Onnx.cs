using System.Text;

namespace Pixelsaurr.Model;

/// <summary>The numbers of the fields used here, from onnx.proto.</summary>
internal static class Onnx
{
    public const int ModelGraph = 7;
    public const int ModelOperatorSet = 8;
    public const int OperatorSetVersion = 2;
    public const int GraphNode = 1;
    public const int GraphOutput = 12;
    public const int GraphValueInfo = 13;
    public const int ValueName = 1;
    public const int NodeInput = 1;
    public const int NodeOutput = 2;
    public const int NodeName = 3;
    public const int NodeOperation = 4;
    public const int NodeAttribute = 5;
    public const int AttributeName = 1;
    public const int AttributeIntegers = 8;
    public const int AttributeType = 20;
    public const int IntegersType = 7;
}

/// <summary>A field of a protobuf message: a number, or a piece of bytes.</summary>
internal readonly record struct Field(int Number, int Kind, ulong Value, ReadOnlyMemory<byte> Bytes)
{
    public Field(int number, ulong value)
        : this(number, Wire.Varint, value, default)
    {
    }

    public Field(int number, ReadOnlyMemory<byte> bytes)
        : this(number, Wire.Block, 0, bytes)
    {
    }

    public Field(int number, string text)
        : this(number, Encoding.UTF8.GetBytes(text))
    {
    }

    public string Text => Encoding.UTF8.GetString(Bytes.Span);
}

/// <summary>Reads and writes the fields of a protobuf message, which is what an ONNX file is.</summary>
internal static class Wire
{
    public const int Varint = 0;
    public const int Block = 2;
    private const int Fixed64 = 1;
    private const int Fixed32 = 5;

    public static List<Field> Read(ReadOnlyMemory<byte> message)
    {
        var fields = new List<Field>();
        var at = 0;
        while (at < message.Length)
        {
            var key = ReadVarint(message.Span, ref at);
            var (number, kind) = ((int)(key >> 3), (int)(key & 7));
            if (kind == Varint)
            {
                fields.Add(new Field(number, ReadVarint(message.Span, ref at)));
                continue;
            }

            var length = kind switch
            {
                Block => (int)ReadVarint(message.Span, ref at),
                Fixed32 => 4,
                Fixed64 => 8,
                _ => throw new InvalidDataException($"Unknown kind of field: {kind}."),
            };
            fields.Add(new Field(number, kind, 0, message.Slice(at, length)));
            at += length;
        }

        return fields;
    }

    public static byte[] Write(IEnumerable<Field> fields)
    {
        using var stream = new MemoryStream();
        foreach (var field in fields)
        {
            WriteVarint(stream, ((ulong)field.Number << 3) | (uint)field.Kind);
            if (field.Kind == Varint)
            {
                WriteVarint(stream, field.Value);
                continue;
            }

            if (field.Kind == Block)
            {
                WriteVarint(stream, (ulong)field.Bytes.Length);
            }

            stream.Write(field.Bytes.Span);
        }

        return stream.ToArray();
    }

    private static ulong ReadVarint(ReadOnlySpan<byte> bytes, ref int at)
    {
        ulong value = 0;
        for (var shift = 0; ; shift += 7)
        {
            var next = bytes[at++];
            value |= (ulong)(next & 127) << shift;
            if (next < 128)
            {
                return value;
            }
        }
    }

    private static void WriteVarint(Stream stream, ulong value)
    {
        for (; value > 127; value >>= 7)
        {
            stream.WriteByte((byte)(value | 128));
        }

        stream.WriteByte((byte)value);
    }
}

/// <summary>A step of the model.</summary>
internal sealed class Node
{
    private readonly List<Field> _fields;

    public Node(ReadOnlyMemory<byte> bytes)
    {
        Bytes = bytes;
        _fields = Wire.Read(bytes);
        Inputs = [.. _fields.Where(f => f.Number == Onnx.NodeInput).Select(f => f.Text)];
        Outputs = [.. _fields.Where(f => f.Number == Onnx.NodeOutput).Select(f => f.Text)];
        Name = _fields.FirstOrDefault(f => f.Number == Onnx.NodeName).Text;
        Operation = _fields.First(f => f.Number == Onnx.NodeOperation).Text;
    }

    public ReadOnlyMemory<byte> Bytes { get; }

    public string Name { get; }

    public string Operation { get; }

    public List<string> Inputs { get; }

    public List<string> Outputs { get; }

    public IEnumerable<Field> Attribute(string name) => _fields.Where(f => f.Number == Onnx.NodeAttribute).Select(f => Wire.Read(f.Bytes))
        .Single(a => a.First(f => f.Number == Onnx.AttributeName).Text == name).Where(f => f.Number == Onnx.AttributeIntegers);

    public static Node Create(string name, string operation, IEnumerable<string> inputs, IEnumerable<string> outputs, IEnumerable<(string Name, long[] Values)> attributes) =>
        new(Wire.Write([
            .. inputs.Select(i => new Field(Onnx.NodeInput, i)),
            .. outputs.Select(o => new Field(Onnx.NodeOutput, o)),
            new Field(Onnx.NodeName, name),
            new Field(Onnx.NodeOperation, operation),
            .. attributes.Select(a => new Field(Onnx.NodeAttribute, Wire.Write([
                new Field(Onnx.AttributeName, a.Name),
                .. a.Values.Select(v => new Field(Onnx.AttributeIntegers, (ulong)v)),
                new Field(Onnx.AttributeType, Onnx.IntegersType)])))]));
}
