# Compare a local reply with ML Bottleneck

After a successful local reply, open **Advanced** and choose **Save performance data…** under that reply. Open [ML Bottleneck's checkpoint explorer](https://mlbottleneck.com/checkpoints.html#desktop) and select the JSON file. The comparison runs in your browser. Desktop makes no network request to save it. No chat text, images, paths, usernames, free-form hardware strings or server URLs are included. A model hint, token counts and timings can still reveal aspects of your workload. Review the file before sharing it.

Each file records a single completed generation with the model already loaded. It includes the context limit, input and emitted token counts, restored input where the worker reports it, prompt time including restoration, decode tokens per second, elapsed time and time to first visible text. The last two are Desktop wall times including formatting and dispatch. Buffered output and hidden reasoning can delay visible text. An early stop or a legacy worker may leave rates or times unknown. Remote replies, failed requests and cancelled streams have no export. Save before closing the chat.

The v1 format identifies four common GGUF names when their worker architecture agrees. An unknown model is anonymous. The first file size helps catch different conversions with the same name. Neither filenames nor sizes authenticate weights, drivers or hardware. The GPU class is a hint. The baseline flag means the worker reported one device, one slot, lossless mode, FP16 KV, no MTP and no speculator. It does not assert greedy sampling, thread settings or the engine version. Image turns and reused prompts are marked separately from fresh text.

For repeatable tests use an empty chat and reset the worker between samples. Hold prompt, sampling, worker, model, token limit and context constant. Record multiple runs. Compare decode separately from the prompt and model load. A short reply at a 32,768 token limit does not measure a full 32K input.

## Reading the comparison

Select your actual device to see the available estimates. **Desktop decode** comes from your reply. The **Arcane 265K short-run estimate** pools two 64-token runs on the Core Ultra 7 265K. A separate [validation run](https://mlbottleneck.com/checkpoints.html#xe1) shows how well that estimate transferred to a longer prompt. The llama.cpp projection uses a different runtime.

A local Gemma file can have the same name as the catalog entry and a different size. In that case the page keeps the measured turn and withholds the checkpoint forecast. An Arcane reference can still appear when the local file size matches the [lab conversion](https://github.com/steveseguin/b70-optimization-lab/blob/580a753898b51c95b5cafc983e4874944deaed0e/arcane/tests/xe_lpg_265k/README.md).
