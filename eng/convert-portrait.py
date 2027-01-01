"""Rebuild the embedded ONNX from Google's pinned MediaPipe Selfie Segmenter.
Build-time only. Python 3.12, onnx 1.17.0, tflite 2.18.0, numpy 2.x.
"""
import hashlib
import pathlib
import sys
import urllib.request

import numpy as np
import onnx
from onnx import helper as h, numpy_helper as tensor
import tflite as f

url = ('https://storage.googleapis.com/mediapipe-models/image_segmenter/'
       'selfie_segmenter_landscape/float16/1/selfie_segmenter_landscape.tflite')
data = pathlib.Path(sys.argv[1]).read_bytes() if len(sys.argv) > 1 else urllib.request.urlopen(url, timeout=60).read()
if hashlib.sha256(data).hexdigest() != '490e9ea734313e0de10fa0cd9e3c6133e36ea4db2b7a49bde9ef019f72796b8e':
    raise ValueError('Unexpected MediaPipe model')
m = f.Model.GetRootAsModel(data, 0)
g = m.Subgraphs(0)
kinds = {v: k for k, v in vars(f.BuiltinOperator).items() if not k.startswith('_')}
nodes, weights, constants = [], [tensor.from_array(np.array([1, 1, 2, 2], np.float32), 'scale'),
                                 tensor.from_array(np.empty(0, np.float32), 'roi')], {}


def options(op, cls):
    result = cls()
    result.Init(op.BuiltinOptions().Bytes, op.BuiltinOptions().Pos)
    return result


def key(idx):
    return 'rgb' if idx == g.Inputs(0) else 'mask' if idx == g.Outputs(0) else f't{idx}'


for i in range(g.OperatorsLength()):
    op = g.Operators(i)
    spec = m.OperatorCodes(op.OpcodeIndex())
    kind = kinds[spec.BuiltinCode()]
    ins = op.InputsAsNumpy()
    x, y = key(ins[0]), key(op.Outputs(0))
    if kind == 'DEQUANTIZE':
        t = g.Tensors(ins[0])
        raw = m.Buffers(t.Buffer()).DataAsNumpy()
        constants[y] = raw.view('<f2').astype(np.float32).reshape(t.ShapeAsNumpy())
    elif kind in ('CONV_2D', 'DEPTHWISE_CONV_2D', 'CUSTOM'):
        w, b = key(ins[1]), key(ins[2])
        attrs = {}
        # Convert OHWI filters to OIHW. Transpose convolution and
        # depthwise filters both place the channel index last.
        if kind == 'CUSTOM':
            assert spec.CustomCode() == b'Convolution2DTransposeBias'
            assert tuple(op.CustomOptionsAsNumpy().view('<i4')) == (1, 2, 2)
            attrs.update(strides=[2, 2])
        else:
            depth = kind == 'DEPTHWISE_CONV_2D'
            o = options(op, f.DepthwiseConv2DOptions if depth else f.Conv2DOptions)
            assert not o.FusedActivationFunction() and o.DilationWFactor() == o.DilationHFactor() == 1
            attrs.update(strides=[o.StrideH(), o.StrideW()], auto_pad='SAME_UPPER' if not o.Padding() else 'VALID')
            if depth:
                assert o.DepthMultiplier() == 1
                attrs['group'] = constants[w].shape[-1]
        filt = constants[w].transpose((0, 3, 1, 2) if kind == 'CONV_2D' else (3, 0, 1, 2))
        weights += [tensor.from_array(filt, w), tensor.from_array(constants[b], b)]
        nodes.append(h.make_node('ConvTranspose' if kind == 'CUSTOM' else 'Conv', [x, w, b], [y], **attrs))
    elif kind == 'HARD_SWISH':
        nodes.append(h.make_node('HardSigmoid', [x], [y + '_g'], alpha=1/6, beta=.5))
        nodes.append(h.make_node('Mul', [x, y + '_g'], [y]))
    elif kind == 'RESIZE_BILINEAR':
        resize = options(op, f.ResizeBilinearOptions)
        assert resize.HalfPixelCenters() and not resize.AlignCorners()
        nodes.append(h.make_node('Resize', [x, 'roi', 'scale'], [y], mode='linear', coordinate_transformation_mode='half_pixel'))
    elif kind == 'MEAN':
        nodes.append(h.make_node('GlobalAveragePool', [x], [y]))
    elif kind in ('ADD', 'MUL'):
        nodes.append(h.make_node(kind.title(), [x, key(ins[1])], [y]))
    else:
        nodes.append(h.make_node({'LOGISTIC': 'Sigmoid', 'RELU': 'Relu'}[kind], [x], [y]))

graph = h.make_graph(nodes, 'MediaPipe Selfie Segmenter Landscape',
                     [h.make_tensor_value_info('rgb', onnx.TensorProto.FLOAT, [1, 3, 144, 256])],
                     [h.make_tensor_value_info('mask', onnx.TensorProto.FLOAT, [1, 1, 144, 256])], weights)
out = h.make_model(graph, opset_imports=[h.make_opsetid('', 11)], producer_name='BaiCut', ir_version=7)
out.doc_string = 'MediaPipe selfie_segmenter_landscape float16 v1, Apache-2.0. Converted to ONNX NCHW FP32 by BaiCut.'
onnx.checker.check_model(out, full_check=True)
file = pathlib.Path(__file__).resolve().parents[1] / 'third_party/mediapipe/selfie-landscape.onnx'
onnx.save(out, file)
print(file.name, file.stat().st_size, hashlib.sha256(file.read_bytes()).hexdigest())
