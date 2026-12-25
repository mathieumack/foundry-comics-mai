class DictationCapture extends AudioWorkletProcessor {
    constructor() {
        super();
        this.step = sampleRate / 16000;
        this.phase = 0;
        this.sum = 0;
        this.output = new Int16Array(1600);
        this.length = 0;
        this.port.onmessage = ({ data }) => {
            if (data === 'flush') {
                this.flush();
                this.port.postMessage('flushed');
            }
        };
    }
    flush() {
        if (this.length) this.port.postMessage(this.output.slice(0, this.length));
        this.length = 0;
    }
    process(inputs) {
        const channels = inputs[0];
        if (!channels?.length) return true;
        for (let i = 0; i < channels[0].length; i++) {
            const value = channels.reduce((sum, channel) => sum + channel[i], 0) / channels.length;
            let remaining = 1;
            // Weighted box filtering preserves the fractional boundary at 44.1 kHz across render quanta.
            while (remaining > 1e-9) {
                const weight = Math.min(this.step - this.phase, remaining);
                this.sum += value * weight;
                this.phase += weight;
                remaining -= weight;
                if (this.phase >= this.step - 1e-9) {
                    const sample = Math.max(-1, Math.min(1, this.sum / this.step));
                    this.output[this.length++] = Math.round(sample * (sample < 0 ? 32768 : 32767));
                    this.sum = this.phase = 0;
                    if (this.length === this.output.length) this.flush();
                }
            }
        }
        return true;
    }
}
registerProcessor('dictation-capture', DictationCapture);
