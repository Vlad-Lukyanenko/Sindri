export function ScreenshotSharingDoc() {
  const section = "space-y-3";
  const heading = "text-base font-semibold text-primary";
  const link = "text-accent-text underline underline-offset-2";

  return (
    <article className="space-y-7 text-sm leading-relaxed text-secondary">
      <section className={section}>
        <h2 className={heading}>Choose an app</h2>
        <ul className="list-disc space-y-1 pl-5">
          <li><strong className="text-primary">Zipline</strong> fits a screenshot hotkey workflow with upload history, short URLs, and per-upload expiration.</li>
          <li><strong className="text-primary">PicoShare</strong> gives you direct download links for arbitrary files through a browser and uses a single passphrase for uploads.</li>
          <li><strong className="text-primary">ShotShare</strong> gives you an image gallery with screenshot previews and share links.</li>
        </ul>
        <p>
          Enable Auto-HTTPS on your VM and point each app’s hostname to the VM. In
          <strong className="text-primary"> Applications → Install App → Media &amp; Sharing</strong>,
          choose the app and enter its hostname. Once it is running, open the HTTPS link on the app card.
        </p>
      </section>

      <section className={section}>
        <h2 className={heading}>Set up Zipline</h2>
        <ol className="list-decimal space-y-2 pl-5">
          <li>
            On first visit, complete the setup screen with a username and a strong password for the
            super-admin account. On a fresh Zipline v3 installation, sign in as <code>administrator</code> with{" "}
            <code>password</code> and change the default password immediately in your account settings.
          </li>
          <li>
            Open your avatar menu and go to <strong className="text-primary">Settings → User</strong>.
            Use the token controls to generate a new API token if needed and copy it. Keep the token and
            any generated uploader configurations private. See <a className={link} href="https://zipline.diced.sh/docs/api/authentication" target="_blank" rel="noreferrer">Zipline API authentication</a>.
          </li>
          <li>
            <strong className="text-primary">Flameshot on Linux.</strong> In Settings, find
            <strong className="text-primary"> Generate Uploaders</strong> and download the Flameshot script.
            Install Flameshot, <code>jq</code>, and the clipboard tool required by the script for your desktop
            session. Run <code>chmod +x /path/to/zipline-script.sh</code> and bind the script to a custom
            keyboard shortcut such as <kbd>Print</kbd>. Take a test screenshot and open the URL copied to
            the clipboard. See the <a className={link} href="https://zipline.diced.sh/docs/guides/uploaders/flameshot" target="_blank" rel="noreferrer">Flameshot guide</a>.
          </li>
          <li>
            <strong className="text-primary">ShareX on Windows.</strong> Under Generate Uploaders,
            choose ShareX, select the file upload option, and download the <code>.sxcu</code> file.
            Import it in <strong className="text-primary">Destinations → Custom uploader settings</strong> and
            select <strong className="text-primary">Custom image uploader</strong> as the image destination.
            Enable uploading and copying the URL in ShareX’s after-capture and after-upload tasks.
            Use your capture hotkey and open the resulting URL. See the <a className={link} href="https://zipline.diced.sh/docs/guides/uploaders/windows-sharex" target="_blank" rel="noreferrer">ShareX guide</a>.
          </li>
        </ol>
        <p>Set an expiration in the dashboard upload options or in the uploader configuration before capturing.</p>
      </section>

      <section className={section}>
        <h2 className={heading}>Set up PicoShare</h2>
        <p>
          On the PicoShare card, copy the <strong className="text-primary">Admin Passphrase</strong> and paste
          it into the sign-in form. This is the <code>PS_SHARED_SECRET</code> saved in the app’s{" "}
          <code>.env</code> file. SindriLab generates a passphrase when you leave the install field blank.
        </p>
        <p>
          Choose a lifetime when uploading a file, then copy its download link. Change the default file
          lifetime in <strong className="text-primary">System → Settings</strong>. Guest upload links have
          their own expiry, which you can set when creating the link.
        </p>
      </section>

      <section className={section}>
        <h2 className={heading}>Set up ShotShare</h2>
        <p>
          On first visit, select <strong className="text-primary">Register</strong> to create the account you
          will use to manage your screenshots. Upload an image and copy its share link from the image page.
        </p>
        <p>
          ShotShare links stay available until you change the image’s visibility or delete it. For
          time-limited sharing, use Zipline or PicoShare.
        </p>
      </section>
    </article>
  );
}
