// Prepares the published BiRefNet lite for Pixelsaurr (docs/DECISIONS.md D-058). Run by tools/fetch-model.*:
//   dotnet run --project tools/Pixelsaurr.Model -- <published model.onnx> <result.onnx>
//
// The published file has each of its 20 deformable convolutions spelled out in some 110 steps, which take 6 GB of memory.
// ONNX has had an operation for that since version 22, and ONNX Runtime does it on the processor. Each group is
// replaced with it; the weights are not touched. The same file in always gives the same file out.
using Pixelsaurr.Model;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: Pixelsaurr.Model <published model.onnx> <result.onnx>");
    return 1;
}

const int OperatorSet = 22;
const string InputConvolution = "/offset_conv/Conv";

var model = Wire.Read(File.ReadAllBytes(args[0]));
var graph = Wire.Read(model.Single(f => f.Number == Onnx.ModelGraph).Bytes);
var nodes = graph.Where(f => f.Number == Onnx.GraphNode).Select(f => new Node(f.Bytes)).ToList();
var byName = nodes.Where(n => n.Name.Length > 0).ToDictionary(n => n.Name);

var replaced = 0;
foreach (var offsets in nodes.Where(n => n.Name.EndsWith(InputConvolution, StringComparison.Ordinal)).ToList())
{
    var group = offsets.Name[..^InputConvolution.Length];
    var last = byName[group + "/Conv"];
    var strength = nodes.Single(n => n.Operation == "Mul" && n.Inputs.Contains(group + "/Sigmoid_output_0"));
    var pads = offsets.Attribute("pads").Select(f => (long)f.Value).ToArray();
    var kernel = last.Attribute("kernel_shape").Select(f => (long)f.Value).ToArray();
    if (pads.Length != 4 || kernel.Length != 2 || last.Inputs.Count != 2)
    {
        throw new InvalidDataException($"{group} is not as expected.");
    }

    nodes[nodes.IndexOf(last)] = Node.Create(group + "/DeformConv", "DeformConv",
        [offsets.Inputs[0], last.Inputs[1], offsets.Outputs[0], string.Empty, strength.Outputs[0]], last.Outputs,
        [("kernel_shape", kernel), ("pads", pads), ("strides", [1, 1])]);
    replaced++;
}

var madeBy = nodes.SelectMany(n => n.Outputs.Select(o => (Name: o, Node: n))).ToDictionary(p => p.Name, p => p.Node);
var needed = new HashSet<Node>();
var pending = new Stack<string>(graph.Where(f => f.Number == Onnx.GraphOutput).Select(f => Wire.Read(f.Bytes).First(v => v.Number == Onnx.ValueName).Text));
while (pending.TryPop(out var name))
{
    if (madeBy.TryGetValue(name, out var node) && needed.Add(node))
    {
        node.Inputs.ForEach(pending.Push);
    }
}

var newGraph = Wire.Write([
    .. nodes.Where(needed.Contains).Select(n => new Field(Onnx.GraphNode, n.Bytes)),
    .. graph.Where(f => f.Number is not (Onnx.GraphNode or Onnx.GraphValueInfo))]);
File.WriteAllBytes(args[1], Wire.Write(model.Select(f => f.Number switch
{
    Onnx.ModelGraph => new Field(f.Number, newGraph),
    Onnx.ModelOperatorSet => new Field(f.Number, Wire.Write([new Field(Onnx.OperatorSetVersion, OperatorSet)])),
    _ => f,
})));
Console.WriteLine($"{replaced} deformable convolutions; {nodes.Count} steps are now {needed.Count}.");
return 0;
