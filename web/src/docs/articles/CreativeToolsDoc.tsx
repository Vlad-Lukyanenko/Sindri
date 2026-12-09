export function CreativeToolsDoc() {
  const section = "space-y-3";
  const heading = "text-base font-semibold text-primary";
  const steps = "list-decimal space-y-2 pl-5";

  return (
    <article className="space-y-7 text-sm leading-relaxed text-secondary">
      <section className={section}>
        <h2 className={heading}>Install and open the tools</h2>
        <p>
          Enable Auto-HTTPS on the VM and point each app’s hostname to it. In{" "}
          <strong className="text-primary">Applications → Install App → Media &amp; Sharing</strong>,
          choose miniPaint or Excalidraw and enter its hostname. Once the app is running, open the
          HTTPS link on its card.
        </p>
      </section>

      <section className={section}>
        <h2 className={heading}>Edit a screenshot in miniPaint</h2>
        <ol className={steps}>
          <li>Copy a screenshot, click the miniPaint canvas, and press <kbd>Ctrl+V</kbd> or <kbd>Cmd+V</kbd> on macOS.</li>
          <li>Use the Layers panel to select the screenshot and keep text or annotations on separate layers. Reorder layers to change which elements appear on top.</li>
          <li>Select the Crop tool, drag around the area you want to keep, and apply the crop. Select a layer and use the Effects menu to preview a filter before applying it.</li>
          <li>Use <strong className="text-primary">File → Save</strong> to export PNG, WebP, or JPG. Save a JSON copy if you want to reopen the project with its layers intact.</li>
        </ol>
        <p>Clipboard paste, local file editing, and export run in your browser. The editor saves the output to your device without uploading the image.</p>
      </section>

      <section className={section}>
        <h2 className={heading}>Draw and save a diagram in Excalidraw</h2>
        <ol className={steps}>
          <li>Use rectangles and labels for services, connect them with arrows, and use the pencil tool for freehand sketches.</li>
          <li>Excalidraw autosaves the scene to your browser’s <code>localStorage</code> for this hostname. Use the same browser profile and URL to resume. Export important work before clearing site data or switching browsers.</li>
          <li>
            Choose <strong className="text-primary">Save to disk</strong> for an editable <code>.excalidraw</code> file.
            To create a PNG or SVG, choose <strong className="text-primary">Export image</strong>. Enable{" "}
            <strong className="text-primary">Embed scene</strong> if you want the exported image to reopen as an editable drawing.
          </li>
          <li>Use <strong className="text-primary">Open</strong> to import a <code>.excalidraw</code> file or a PNG or SVG with an embedded scene.</li>
        </ol>
        <p>The standalone container serves the editor. It runs without a collaboration server, so share exported files to exchange drawings with others.</p>
      </section>
    </article>
  );
}
