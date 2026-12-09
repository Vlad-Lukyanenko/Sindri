import { CodeBlock } from "../components/CodeBlock";

export function DeveloperToolsDoc() {
  const section = "space-y-3";
  const heading = "text-base font-semibold text-primary";
  const steps = "list-decimal space-y-2 pl-5";

  return (
    <article className="space-y-7 text-sm leading-relaxed text-secondary">
      <section className={section}>
        <h2 className={heading}>Install Forgejo or Plane</h2>
        <p>
          Enable <strong className="text-primary">Auto-HTTPS</strong> on the VM and point each
          app’s DNS hostname at that VM. Open <strong className="text-primary">
          Applications → Install App → Developer Tools</strong>, choose the app, and enter its
          hostname. Caddy serves each app over HTTPS.
        </p>
      </section>

      <section className={section}>
        <h2 className={heading}>Set up Forgejo</h2>
        <ol className={steps}>
          <li>
            Open your Forgejo HTTPS link and sign in using <strong>Admin Username</strong> and the
            generated <strong>Admin Password</strong> from the Applications card. The card keeps
            the original bootstrap password if you change your password in Forgejo.
          </li>
          <li>
            In Forgejo, go to <strong>Settings → SSH / GPG Keys → Add Key</strong> and paste your SSH
            public key, such as the contents of <code>~/.ssh/id_ed25519.pub</code>.
          </li>
          <li>
            Create a repository, then use its SSH clone URL. The example uses the default Git SSH
            port <code>2222</code>. Use the port shown in <strong>SSH Clone Base</strong> if you
            configured a different one.
          </li>
        </ol>
        <CodeBlock code="git clone ssh://git@git.example.com:2222/my-team/my-repo.git" />
      </section>

      <section className={section}>
        <h2 className={heading}>Publish and deploy a private container image</h2>
        <ol className={steps}>
          <li>Create a private Forgejo organization for the image namespace, such as <code>my-team</code>.
            Forgejo package visibility follows the package owner.</li>
          <li>
            Create a Forgejo access token with package write access. Run the following commands
            and enter the token at the password prompt. Replace the hostname, account, organization,
            and image with your own values.
          </li>
        </ol>
        <CodeBlock code={`docker login git.example.com -u forgejo-admin
docker tag my-app:1.0 git.example.com/my-team/my-app:1.0
docker push git.example.com/my-team/my-app:1.0`} />
        <p>
          On the deployment VM, run <code>docker login git.example.com</code> as the same account
          SindriLab uses to run Docker. Use <code>sudo docker login git.example.com</code> if your
          server is configured to run Docker with sudo. Authenticate with an account that can read
          the private package and a token with package read access.
        </p>
        <p>
          Commit the following <code>Dockerfile</code> to a Git repository. In SindriLab, select
          <strong> Applications → Deploy App</strong>, provide the repository’s HTTPS URL, branch,
          Dockerfile path, and the port the image listens on. For a private Git repository, also
          supply a Git access token with repository read access.
        </p>
        <CodeBlock code="FROM git.example.com/my-team/my-app:1.0" />
      </section>

      <section className={section}>
        <h2 className={heading}>Set up Plane</h2>
        <ol className={steps}>
          <li>
            Open <code>https://plane.example.com/god-mode/</code> using your hostname or copy
            <strong> Instance Admin Setup</strong> from the Applications card. Create the first
            Instance Admin account.
          </li>
          <li>
            Under <strong>God Mode → Authentication</strong>, turn off
            <strong> Allow anyone to sign up without an invite</strong> and save.
          </li>
          <li>
            Create a workspace and your first project. Add work items and define statuses such as
            Todo, In Progress, and Done.
          </li>
          <li>
            Enable <strong>Cycles</strong> in the project’s settings if needed, create a cycle
            with sprint dates, and add work items to it. In the project’s work items view,
            select the board layout and group by status for a Kanban board.
          </li>
        </ol>
      </section>
    </article>
  );
}
