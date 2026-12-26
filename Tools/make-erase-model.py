"""Makes Snapario/Picture/Erase.mlpackage, the network behind Erase in photos, from MI-GAN.

Get migan_pipeline_v2.onnx (28 MB) from https://huggingface.co/andraniksargsyan/migan, then:
  uv run --python 3.12 --with 'torch==2.7.0' --with 'torchvision==0.22.0' --with onnx --with onnxruntime \\
    --with onnx2torch --with coremltools Tools/make-erase-model.py migan_pipeline_v2.onnx

Only the network is taken. The steps round it in that file let some of the hidden part through, so
`PhotoFill` does them instead.
"""
import sys, tempfile, pathlib
import coremltools as ct, coremltools.optimize.coreml as cto, onnx, onnxruntime as ort, torch
from onnx2torch import convert

SHA = "6f1f3530a1a2324b19752018ce756088b07973cda8d7d890034ace5c8a48c40b"
source, out = pathlib.Path(sys.argv[1]), pathlib.Path(__file__).parent.parent / "Snapario/Picture/Erase.mlpackage"
import hashlib
assert hashlib.sha256(source.read_bytes()).hexdigest() == SHA, "not the file this was made for"
with tempfile.TemporaryDirectory() as folder:
    net, flat = f"{folder}/net.onnx", f"{folder}/flat.onnx"
    first, last = "/Concat_23_output_0", "/model/synthesis/b512/Add_1_output_0"
    onnx.utils.extract_model(str(source), net, [first], [last], check_model=False)
    model = onnx.load(net)
    size = model.graph.input[0].type.tensor_type.shape.dim
    del size[:]
    for value in (1, 4, 512, 512):
        size.add().dim_value = value
    onnx.save(model, net)
    options = ort.SessionOptions()
    options.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_BASIC
    options.optimized_model_filepath = flat
    ort.InferenceSession(net, options, providers=["CPUExecutionProvider"])
    traced = torch.jit.trace(convert(onnx.load(flat)).eval(), torch.zeros(1, 4, 512, 512))
made = ct.convert(traced, inputs=[ct.TensorType("x", (1, 4, 512, 512))], outputs=[ct.TensorType("y")],
                  minimum_deployment_target=ct.target.macOS14, compute_precision=ct.precision.FLOAT16)
made = cto.linear_quantize_weights(made, cto.OptimizationConfig(global_config=cto.OpLinearQuantizerConfig(mode="linear_symmetric")))
made.author = "MI-GAN by Picsart AI Research (PAIR)"
made.license = "MIT License, Copyright (c) 2024 Picsart AI Research (PAIR)"
made.short_description = "Paints what is missing in a photo"
made.save(str(out))
