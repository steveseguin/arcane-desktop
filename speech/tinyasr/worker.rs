// SPDX-License-Identifier: GPL-3.0-or-later
// Optional Windows microphone worker. Desktop sends one complete utterance
// per frame, including for a preview. Never carry audio across requests.
use std::io::{self, ErrorKind, Read, Write};
use tinyasr::{Models, Transcription};

const MAX_INPUT: usize = 4 * 1024 * 1024;

// Only accept the exact PCM WAV layout emitted by Speech.FinishWave.
// General recording imports use the existing Whisper decoder.
fn samples(wave: &[u8]) -> io::Result<Vec<f32>> {
    let u32_at = |i| u32::from_le_bytes(wave[i..i + 4].try_into().unwrap()) as usize;
    if wave.len() <= 44 || wave.len() % 2 != 0
        || &wave[..4] != b"RIFF" || u32_at(4) != wave.len() - 8
        || &wave[8..16] != b"WAVEfmt " || u32_at(16) != 16
        || wave[20..24] != [1, 0, 1, 0] || u32_at(24) != 16000 || u32_at(28) != 32000
        || wave[32..36] != [2, 0, 16, 0] || &wave[36..40] != b"data"
        || u32_at(40) != wave.len() - 44
    {
        return Err(ErrorKind::InvalidData.into());
    }
    Ok(wave[44..].chunks_exact(2)
        .map(|pair| i16::from_le_bytes([pair[0], pair[1]]) as f32 / 32768.0)
        .collect())
}

fn recognize(models: &Models, wave: &[u8]) -> io::Result<String> {
    let audio = samples(wave)?;
    let mut decoder = Transcription::new(models, "en", 4).map_err(io::Error::other)?;
    decoder.push(&audio);
    decoder.finish();
    let mut text = String::new();
    for word in decoder.flatten() {
        if !text.is_empty() && !word.join {
            text.push(' ');
        }
        text.push_str(&word.text);
    }
    Ok(text)
}

fn main() -> io::Result<()> {
    let mut models = Models::load_file("models/en-ru-uk.tzf", "models/silero_vad.onnx")
        .map_err(io::Error::other)?;
    models.set_threads(4);
    let mut input = io::stdin().lock();
    let mut output = io::stdout().lock();
    let mut header = [0; 4];
    while input.read(&mut header[..1])? != 0 {
        input.read_exact(&mut header[1..])?;
        let size = u32::from_le_bytes(header) as usize;
        if size > MAX_INPUT {
            return Err(ErrorKind::InvalidData.into());
        }
        // Empty input warms the model. A single zero ends every response,
        // including silence, for which there is no transcript frame.
        if size != 0 {
            let mut wave = vec![0; size];
            input.read_exact(&mut wave)?;
            let text = recognize(&models, &wave)?;
            if !text.is_empty() {
                output.write_all(&(text.len() as u32).to_le_bytes())?;
                output.write_all(text.as_bytes())?;
            }
        }
        output.write_all(&0u32.to_le_bytes())?;
        output.flush()?;
    }
    Ok(())
}
