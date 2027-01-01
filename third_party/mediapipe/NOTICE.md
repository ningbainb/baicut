# MediaPipe Selfie Segmenter (landscape)

Google, MediaPipe Authors. Provided under the [Apache License 2.0](LICENSE).
[Model card](https://storage.googleapis.com/mediapipe-assets/Model%20Card%20MediaPipe%20Selfie%20Segmentation.pdf) · [Google AI Edge](https://developers.google.com/edge/mediapipe/solutions/vision/image_segmenter)

BaiCut converts Google's [float16 v1 TFLite weights](https://storage.googleapis.com/mediapipe-models/image_segmenter/selfie_segmenter_landscape/float16/1/selfie_segmenter_landscape.tflite) to an ONNX opset 11 network with NCHW input. The conversion expands the stored coefficients to float32, transposes filters and expresses hard swish and the custom transpose convolution as standard operators. No retraining or additional data is involved.

The Windows application embeds the converted model. Rebuild it using `eng/convert-portrait.py` in the source tree.

- Original SHA-256 `490e9ea734313e0de10fa0cd9e3c6133e36ea4db2b7a49bde9ef019f72796b8e`
- Converted SHA-256 `28072d1be60957584a55241975735e59056d1dda2141b5523530dc19ddde5fd1`
