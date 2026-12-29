// Atomic publication renames a queued file into place. Coalesce notifications
// and use the existing FIFO reader. The heartbeat covers missed events, old
// files, retries and filesystems without watch support.
export function watchOutbox(folder, flush) {
    let timer;
    let watcher;
    const close = () => {
        watcher?.close();
        watcher = undefined;
        clearTimeout(timer);
    };
    try {
        watcher = watch(folder, { persistent: false }, (event, file) => {
            if (!watcher || timer || event !== "rename" || !file?.endsWith(".json") ||
                !existsSync(path.join(folder, file)))
                return;
            timer = setTimeout(() => {
                timer = undefined;
                if (watcher)
                    flush();
            }, 10);
        });
        watcher.on("error", close);
    }
    catch {
        close();
    }
    return close;
}
