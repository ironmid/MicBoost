use nnnoiseless::DenoiseState;

const FRAME: usize = DenoiseState::FRAME_SIZE;
const SCALE: f32 = 32768.0; // RNNoise works in 16-bit sample units

#[no_mangle]
pub extern "C" fn denoise_new() -> *mut DenoiseState<'static> {
    Box::into_raw(DenoiseState::new())
}

/// Denoises one 480-sample, 48 kHz mono frame in place and returns the speech probability.
///
/// # Safety
/// `state` must come from `denoise_new`; `samples` must point to 480 floats.
#[no_mangle]
pub unsafe extern "C" fn denoise_process(state: *mut DenoiseState<'static>, samples: *mut f32) -> f32 {
    let samples = std::slice::from_raw_parts_mut(samples, FRAME);
    let mut input = [0.0; FRAME];
    for (i, s) in input.iter_mut().zip(samples.iter()) {
        *i = s * SCALE;
    }
    let speech = (*state).process_frame(samples, &input);
    for s in samples {
        *s /= SCALE;
    }
    speech
}

/// # Safety
/// `state` must come from `denoise_new` and not be used afterwards.
#[no_mangle]
pub unsafe extern "C" fn denoise_free(state: *mut DenoiseState<'static>) {
    drop(Box::from_raw(state));
}
