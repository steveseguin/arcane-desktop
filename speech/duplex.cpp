// One WebRTC audio processing module per conversation. No devices or threads
// cross this boundary. The caller supplies 10 ms of mono PCM16 per channel.
#include "api/audio/builtin_audio_processing_builder.h"
#include "api/environment/environment_factory.h"
#include "common_audio/vad/include/webrtc_vad.h"

#define API extern "C" __declspec(dllexport)
using webrtc::AudioProcessing;

struct Processor {
    webrtc::scoped_refptr<AudioProcessing> apm;
    VadInst* vad = WebRtcVad_Create();
    ~Processor() { if (vad) WebRtcVad_Free(vad); }
};

API Processor* CreateProcessor() noexcept {
    try {
        AudioProcessing::Config cfg;
        cfg.echo_canceller.enabled = true;
        cfg.high_pass_filter.enabled = true;
        cfg.noise_suppression.enabled = true;
        cfg.noise_suppression.level = AudioProcessing::Config::NoiseSuppression::kHigh;
        cfg.gain_controller2.enabled = true;
        auto& digital = cfg.gain_controller2.adaptive_digital;
        digital.enabled = true;
        digital.initial_gain_db = 3.0f;
        digital.max_gain_db = 18.0f;
        auto processor = std::make_unique<Processor>();
        if (!processor->vad || WebRtcVad_Init(processor->vad) ||
            WebRtcVad_set_mode(processor->vad, 2)) return nullptr;
        webrtc::EchoCanceller3Config aec;
        // Give a near-end word priority sooner during simultaneous speech.
        aec.suppressor.dominant_nearend_detection.trigger_threshold = 3;
        aec.suppressor.dominant_nearend_detection.enr_threshold = 0.75f;
        processor->apm = webrtc::BuiltinAudioProcessingBuilder(cfg)
            .SetEchoCancellerConfig(aec, std::nullopt).Build(webrtc::CreateEnvironment());
        if (!processor->apm || processor->apm->Initialize() != 0) return nullptr;
        return processor.release();
    } catch (...) { return nullptr; }
}

API void ReleaseProcessor(Processor* processor) noexcept {
    delete processor;
}

// Return a near-end voice decision (0/1), or -1 on any processing error.
API int ProcessFrame(Processor* processor, const int16_t* render,
                     int16_t* mic, int delay_ms) noexcept {
    try {
        const webrtc::StreamConfig mono(16000, 1);
        int16_t played[160];
        if (!processor || !mic || !render) return -1;
        auto& apm = processor->apm;
        if (apm->ProcessReverseStream(render, mono, mono, played) ||
            apm->set_stream_delay_ms(delay_ms) ||
            apm->ProcessStream(mic, mono, mono, mic)) return -1;
        return WebRtcVad_Process(processor->vad, 16000, mic, 160);
    } catch (...) { return -1; }
}
