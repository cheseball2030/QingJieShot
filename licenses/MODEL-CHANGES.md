# Third-party components and modified models

## PP-OCRv6 small

The enhanced build includes two modified ONNX models. The upstream weights are copyright Baidu and/or the applicable PaddleOCR rights holders and licensed under the Apache License, Version 2.0. See [LICENSE](LICENSE) and [MODEL_LICENSES.md](MODEL_LICENSES.md) for attribution and terms.

| Bundled model | Source inside the [RapidOCR 3.10.1](https://pypi.org/project/rapidocr/3.10.1/) distribution | Original SHA-256 |
| --- | --- | --- |
| src/models/det.br | rapidocr/models/PP-OCRv6_det_small.onnx | 090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f |
| src/models/rec.br | rapidocr/models/PP-OCRv6_rec_small.onnx | 6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884 |

Both files were converted for this project. Large multidimensional weights use per-channel INT8 storage with Cast and Mul operations. Selected smaller recognition tensors use FP16 storage. The conversion retains the original input, output and embedded alphabet, uses IR 9 and compresses the transformed graphs with Brotli. Numerical results can differ from the originals. The Lite executable does not include the models.

To regenerate, place the two original files in a separate directory and run the following from the repository root with Node.js 24 on little-endian Windows.

```powershell
node tools/build-models.mjs path/to/originals src/models
```

The converter verifies the two input hashes and the Brotli round trip. No npm packages are required.

## ONNX Runtime

The enhanced build uses Microsoft.ML.OnnxRuntime.Managed 1.17.3 and the compatible native runtime already present on Windows. See [Microsoft's MIT license](ONNXRuntime-LICENSE.txt) and [third-party notices](ONNXRuntime-ThirdPartyNotices.txt).

## Local translation

The optional adapter in Kit.cs uses the interface described by the [Chromium on-device translation service](https://github.com/chromium/chromium/tree/main/components/on_device_translation/service). The project does not redistribute Chrome, TranslateKit or Google language packs. Their names identify components installed independently on the user's computer.

The licenses in this directory apply to their respective third-party components.
