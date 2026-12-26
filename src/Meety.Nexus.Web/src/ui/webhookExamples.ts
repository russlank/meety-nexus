/** Ready to run with a new webhook: the token in a header (preferred), the address alone, and JavaScript. */
export function webhookExamples(url: string, token: string) {
  const hooks = url.slice(0, url.lastIndexOf('/'));
  return [
    {
      label: 'curl',
      code: [
        `curl -X POST '${hooks}' \\`,
        `  -H 'Authorization: Bearer ${token}' \\`,
        `  -H 'Content-Type: application/json' \\`,
        `  -d '{"text": "Hello from **curl**"}'`,
      ].join('\n'),
    },
    {
      label: 'curl, token in the address',
      code: [
        `curl -X POST '${url}' \\`,
        `  -H 'Content-Type: application/json' \\`,
        `  -d '{"text": "Hello from **curl**"}'`,
      ].join('\n'),
    },
    {
      label: 'JavaScript',
      code: [
        `await fetch('${hooks}', {`,
        `  method: 'POST',`,
        `  headers: { Authorization: 'Bearer ${token}', 'Content-Type': 'application/json' },`,
        `  body: JSON.stringify({ text: 'Hello from **JavaScript**' }),`,
        `});`,
      ].join('\n'),
    },
  ];
}
