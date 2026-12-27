/** Ready to run with a new webhook: the token in a header (preferred), the address alone, and JavaScript.
 * Each posts a hello in the app's name. */
export function webhookExamples(url: string, token: string, name: string) {
  const hooks = url.slice(0, url.lastIndexOf('/'));
  const hello = (via: string) => `Hello from **${name}** via **${via}**`;
  // JSON in single quotes for the shell: only a single quote needs care there.
  const curlBody = `'${JSON.stringify({ text: hello('curl') }).replaceAll("'", "'\\''")}'`;
  return [
    {
      label: 'curl',
      code: [
        `curl -X POST '${hooks}' \\`,
        `  -H 'Authorization: Bearer ${token}' \\`,
        `  -H 'Content-Type: application/json' \\`,
        `  -d ${curlBody}`,
      ].join('\n'),
    },
    {
      label: 'curl, token in the address',
      code: [
        `curl -X POST '${url}' \\`,
        `  -H 'Content-Type: application/json' \\`,
        `  -d ${curlBody}`,
      ].join('\n'),
    },
    {
      label: 'JavaScript',
      code: [
        `await fetch('${hooks}', {`,
        `  method: 'POST',`,
        `  headers: { Authorization: 'Bearer ${token}', 'Content-Type': 'application/json' },`,
        `  body: JSON.stringify({ text: ${JSON.stringify(hello('JavaScript'))} }),`,
        `});`,
      ].join('\n'),
    },
  ];
}
