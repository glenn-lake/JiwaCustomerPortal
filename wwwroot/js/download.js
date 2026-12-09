// Saves content produced on the server as a file in the browser.
// Used by JiwaAPIAutoQueryGrid's CSV export: import("./js/download.js") then downloadFileFromStream(...)

// streamReference is a .NET DotNetStreamReference (streamed over the circuit, so large files don't hit message size limits).
export async function downloadFileFromStream(fileName, contentType, streamReference) {
    const buffer = await streamReference.arrayBuffer();
    downloadBlob(fileName, new Blob([buffer], { type: contentType }));
}

// Convenience for small text payloads passed directly as a string.
export function downloadText(fileName, contentType, text) {
    downloadBlob(fileName, new Blob([text], { type: contentType }));
}

function downloadBlob(fileName, blob) {
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement("a");
    anchor.href = url;
    anchor.download = fileName ?? "download";
    anchor.style.display = "none";
    document.body.appendChild(anchor);
    anchor.click();
    anchor.remove();
    // give the browser a moment to start the download before releasing the blob
    setTimeout(() => URL.revokeObjectURL(url), 1000);
}
