// Runs calculations beside the page. An aborted calculation only loses its worker when a newer one is waiting for it.
export class Aborted extends Error {}

export class Pool {
    #queue = [];
    #workers = [];
    #next = 1;

    constructor(create, size) {
        this.create = create;
        this.size = size;
    }

    /** Lower priorities run first. */
    run(task, input, { signal, priority = 1 } = {}) {
        return new Promise((resolve, reject) => {
            if (signal?.aborted) { reject(new Aborted()); return; }
            const job = { id: this.#next++, task, input, priority, resolve, reject, aborted: false };
            signal?.addEventListener('abort', () => {
                job.aborted = true;
                const at = this.#queue.indexOf(job);
                if (at >= 0) this.#queue.splice(at, 1);
                reject(new Aborted());
            }, { once: true });
            let at = this.#queue.findIndex(other => other.priority > priority);
            this.#queue.splice(at < 0 ? this.#queue.length : at, 0, job);
            this.#pump();
        });
    }

    #pump() {
        while (this.#queue.length > 0) {
            let slot = this.#workers.find(w => !w.job);
            if (!slot && this.#workers.length < this.size) this.#workers.push(slot = this.#start());
            if (!slot) {
                const stale = this.#workers.findIndex(w => w.job.aborted);
                if (stale < 0) return;
                this.#workers[stale].worker.terminate();
                slot = this.#workers[stale] = this.#start();
            }
            slot.job = this.#queue.shift();
            slot.worker.postMessage({ id: slot.job.id, task: slot.job.task, input: slot.job.input });
        }
    }

    #start() {
        const slot = { worker: this.create(), job: null };
        const finish = (error, result) => {
            const job = slot.job;
            slot.job = null;
            if (job && !job.aborted) error ? job.reject(new Error(error)) : job.resolve(result);
            this.#pump();
        };
        slot.worker.onmessage = ({ data }) => { if (slot.job?.id === data.id) finish(data.error, data.result); };
        slot.worker.onerror = event => {
            event.preventDefault?.();
            // A broken worker is replaced with the next calculation.
            this.#workers = this.#workers.filter(w => w !== slot);
            slot.worker.terminate();
            finish('worker');
        };
        return slot;
    }
}
