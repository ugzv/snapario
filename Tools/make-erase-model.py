"""Makes the network behind Erase in photos from LaMa: Snapario/Picture/Erase.mlpackage for the Mac
and windows/Snapario/Assets/Erase.onnx for Windows. Add `mac` or `windows` to make only one.

Get lama_fp32.onnx (208 MB) from https://huggingface.co/Carve/LaMa-ONNX, then:
  uv run --python 3.12 --with 'torch==2.7.0' --with onnx --with onnxruntime --with coremltools \\
    Tools/make-erase-model.py lama_fp32.onnx

The network is built anew with the published weights. Its Fourier transforms are written as plain
multiplications here, which makes it several times faster and gives the same picture.
"""
import hashlib, math, pathlib, sys, tempfile
import numpy as np, onnx, onnxruntime as ort, torch
from torch import nn
from torch.nn import functional as F

SHA = "1faef5301d78db7dda502fe59966957ec4b79dd64e16f03ed96913c7a4eb68d6"
AUTHOR = "LaMa by Samsung Research"
LICENCE = "Apache License 2.0, Copyright 2021 Samsung Research"
ABOUT = "Paints what is missing in a photo"
root = pathlib.Path(__file__).parent.parent
source, only = pathlib.Path(sys.argv[1]), sys.argv[2:]
assert hashlib.sha256(source.read_bytes()).hexdigest() == SHA, "not the file this was made for"

published = onnx.load(source)
weights = {w.name: torch.from_numpy(onnx.numpy_helper.to_array(w).copy()) for w in published.graph.initializer}
convs = {n.name.replace("/generator/model/model.", "").replace("/ConvTranspose", "").replace("/Conv", ""): [weights[i] for i in n.input[1:]]
         for n in published.graph.node if n.op_type in ("Conv", "ConvTranspose")}
SIZE = 64  # the side of what is transformed: an eighth of the picture's
HALF = SIZE // 2 + 1


def conv(name, stride=1, pad=0):
    weight, *bias = convs[name]
    made = nn.Conv2d(weight.shape[1], weight.shape[0], weight.shape[2], stride, bias=bool(bias))
    made.weight.data = weight
    if bias:
        made.bias.data = bias[0]
    return nn.Sequential(nn.ReflectionPad2d(pad), made) if pad else made


def norm(name):
    name = "model.generator.model." + name
    made = nn.BatchNorm2d(len(weights[name + ".weight"]), eps=1e-5)
    made.weight.data, made.bias.data = weights[name + ".weight"], weights[name + ".bias"]
    made.running_mean, made.running_var = weights[name + ".running_mean"], weights[name + ".running_var"]
    return made


class Fourier(nn.Module):
    def __init__(self, name):
        super().__init__()
        weight, bias = convs[name]
        half = weight.shape[1] // 2
        # The published one keeps each channel's real and imaginary part side by side.
        order = torch.cat([torch.arange(0, 2 * half, 2), torch.arange(1, 2 * half, 2)])
        self.conv = nn.Conv2d(2 * half, 2 * half, 1)
        self.conv.weight.data, self.conv.bias.data = weight[order][:, order].contiguous(), bias[order]
        steps = torch.arange(SIZE, dtype=torch.float64)
        turns = 2 * math.pi * steps[:, None] * steps[None] / SIZE
        cos, sin = (turns.cos() / SIZE ** 0.5).float(), (turns.sin() / SIZE ** 0.5).float()
        twice = torch.full((HALF,), 2.0)
        twice[0] = twice[-1] = 1
        for key, table in dict(across_cos=cos[:, :HALF], across_sin=sin[:, :HALF], cos=cos, sin=sin,
                               back_cos=(cos[:, :HALF] * twice).T, back_sin=(sin[:, :HALF] * twice).T).items():
            self.register_buffer(key, table.contiguous()[None, None])

    def forward(self, x):
        real, imaginary = x @ self.across_cos, -(x @ self.across_sin)
        x = F.relu(self.conv(torch.cat([self.cos @ real + self.sin @ imaginary, self.cos @ imaginary - self.sin @ real], 1)))
        real, imaginary = x.chunk(2, 1)
        return (self.cos @ real - self.sin @ imaginary) @ self.back_cos - (self.cos @ imaginary + self.sin @ real) @ self.back_sin


class Step(nn.Module):
    """What is near goes through ordinary convolutions, what is far through the transform."""
    def __init__(self, name):
        super().__init__()
        parts, dotted = name + "/ffc/", name.replace("/", ".")
        self.near, self.near_far, self.far_near = conv(parts + "convl2l", 1, 1), conv(parts + "convl2g", 1, 1), conv(parts + "convg2l", 1, 1)
        self.into, self.fourier, self.out = conv(parts + "convg2g/conv1/conv1.0"), Fourier(parts + "convg2g/fu/conv_layer"), conv(parts + "convg2g/conv2")
        self.norm_near, self.norm_far = norm(dotted + ".bn_l"), norm(dotted + ".bn_g")

    def forward(self, near, far):
        seen = F.relu(self.into(far))
        return (F.relu(self.norm_near(self.near(near) + self.far_near(far))),
                F.relu(self.norm_far(self.near_far(near) + self.out(seen + self.fourier(seen)))))


class Lama(nn.Module):
    def __init__(self):
        super().__init__()
        self.down = nn.ModuleList([conv("1/ffc/convl2l", 1, 3), conv("2/ffc/convl2l", 2, 1), conv("3/ffc/convl2l", 2, 1)])
        self.near, self.far = conv("4/ffc/convl2l", 2, 1), conv("4/ffc/convl2g", 2, 1)
        self.blocks = nn.ModuleList([nn.ModuleList([Step(f"{i}/conv1"), Step(f"{i}/conv2")]) for i in range(5, 23)])
        up = []
        for i in (24, 27, 30):
            weight, bias = convs[str(i)]
            made = nn.ConvTranspose2d(weight.shape[0], weight.shape[1], 3, 2, 1, 1)
            made.weight.data, made.bias.data = weight, bias
            up += [made, norm(str(i + 1)), nn.ReLU()]
        self.up = nn.Sequential(*up, conv("34", 1, 3))

    def forward(self, x):
        """In and out as `PhotoFill.Painter` has it."""
        missing = 0.5 - x[:, :1]
        x = torch.cat([(x[:, 1:] * 0.5 + 0.5) * (1 - missing), missing], 1)
        for step in self.down:
            x = F.relu(step(x))
        near, far = F.relu(self.near(x)), F.relu(self.far(x))
        for first, second in self.blocks:
            more_near, more_far = second(*first(near, far))
            near, far = near + more_near, far + more_far
        return torch.sigmoid(self.up(torch.cat([near, far], 1))) * 2 - 1


def check(run, most, what):
    """Compares it with the published one, inside the missing part of a made-up picture."""
    picture = F.interpolate(torch.rand(1, 3, 16, 16, generator=torch.Generator().manual_seed(1)), 512, mode="bilinear")
    missing = torch.zeros(1, 1, 512, 512)
    missing[:, :, 150:350, 180:400] = 1
    right = ort.InferenceSession(str(source), providers=["CPUExecutionProvider"]).run(None, {"image": picture.numpy(), "mask": missing.numpy()})[0]
    made = run(torch.cat([0.5 - missing, (picture * 2 - 1) * (1 - missing)], 1))
    off = np.abs((made + 1) * 127.5 - right)[0][:, missing[0, 0].numpy() > 0].mean()
    print(f"{what}: off by {off:.2f} of 255")
    assert off < most


def for_windows(path, target):
    """The network with its weights as 8-bit numbers, one scale a channel. What it works out stays
    in floats, so only the file gets smaller."""
    model = onnx.load(path)
    graph, unpack = model.graph, []
    steps = [n for n in graph.node if n.op_type in ("Conv", "ConvTranspose")]
    across = {n.input[1]: 1 if n.op_type == "ConvTranspose" else 0 for n in steps[1:-1]}
    for weight in [w for w in graph.initializer if w.name in across]:
        axis, values = across[weight.name], onnx.numpy_helper.to_array(weight)
        scale = np.abs(values).max(tuple(d for d in range(4) if d != axis)) / 127
        scale[scale == 0] = 1
        packed = np.round(values / scale.reshape([-1 if d == axis else 1 for d in range(4)])).astype(np.int8)
        names = [weight.name + end for end in ("_int8", "_scale", "_zero")]
        for name, array in zip(names, (packed, scale.astype(np.float32), np.zeros(len(scale), np.int8))):
            graph.initializer.append(onnx.numpy_helper.from_array(array, name))
        unpack.append(onnx.helper.make_node("DequantizeLinear", names, [weight.name], axis=axis))
        graph.initializer.remove(weight)
    nodes = unpack + list(graph.node)
    del graph.node[:]
    graph.node.extend(nodes)
    del graph.value_info[:]
    model.producer_name, model.doc_string = AUTHOR, f"{LICENCE}. {ABOUT}."
    onnx.checker.check_model(model)
    onnx.save(model, target)


net, blank = Lama().eval(), torch.zeros(1, 4, 512, 512)
blank[:, 0] = 0.5
with torch.no_grad():
    check(lambda x: net(x).numpy(), 0.01, "built anew")

# The first and last layers stay as they are in both: rounding the first tints the whole picture.
if only != ["mac"]:
    out = root / "windows/Snapario/Assets/Erase.onnx"
    with tempfile.TemporaryDirectory() as folder:
        torch.onnx.export(net, blank, f"{folder}/net.onnx", input_names=["x"], output_names=["y"], opset_version=17)
        for_windows(f"{folder}/net.onnx", out)
    session = ort.InferenceSession(str(out), providers=["CPUExecutionProvider"])
    check(lambda x: session.run(None, {"x": x.numpy()})[0], 3, "for Windows")

if only != ["windows"]:
    import coremltools as ct, coremltools.optimize.coreml as cto
    # Half precision runs over in some pictures.
    made = ct.convert(torch.jit.trace(net, blank), inputs=[ct.TensorType("x", (1, 4, 512, 512))], outputs=[ct.TensorType("y")],
                      minimum_deployment_target=ct.target.macOS15, compute_precision=ct.precision.FLOAT32, compute_units=ct.ComputeUnit.CPU_ONLY)
    steps = [o for o in made._mil_program.functions["main"].operations if o.op_type in ("conv", "conv_transpose")]
    small = cto.OpLinearQuantizerConfig(mode="linear_symmetric")
    made = cto.linear_quantize_weights(made, cto.OptimizationConfig(op_type_configs={"conv": small, "conv_transpose": small},
                                                                    op_name_configs={o.name: None for o in (steps[0], steps[-1])}))
    made.author, made.license, made.short_description = AUTHOR, LICENCE, ABOUT
    made.save(str(root / "Snapario/Picture/Erase.mlpackage"))
    check(lambda x: made.predict({"x": x.numpy()})["y"], 3, "for the Mac")
