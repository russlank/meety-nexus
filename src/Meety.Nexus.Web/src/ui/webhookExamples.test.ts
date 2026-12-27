import { expect, test } from 'vitest';
import { webhookExamples } from './webhookExamples';

test('the examples post to the webhook with its token, in a header or in the address', () => {
  const [header, address, script] = webhookExamples(
    'https://nexus.example/hooks/abc',
    'abc',
    'Bob\'s "CI"',
  );
  expect(header?.code).toContain("curl -X POST 'https://nexus.example/hooks' \\");
  expect(header?.code).toContain("-H 'Authorization: Bearer abc'");
  expect(address?.code).toContain("curl -X POST 'https://nexus.example/hooks/abc' \\");
  expect(address?.code).not.toContain('Authorization');
  expect(script?.code).toContain("await fetch('https://nexus.example/hooks', {");
  expect(script?.code).toContain("Authorization: 'Bearer abc'");
});

test('the examples say hello in the name of the app, whatever its quotes', () => {
  const [header, , script] = webhookExamples(
    'https://nexus.example/hooks/abc',
    'abc',
    'Bob\'s "CI"',
  );
  // The shell ends the quote, adds one, and starts again; the JSON escapes its own quotes.
  expect(header?.code).toContain(`-d '{"text":"Hello from **Bob'\\''s \\"CI\\"** via **curl**"}'`);
  expect(script?.code).toContain(`text: "Hello from **Bob's \\"CI\\"** via **JavaScript**"`);
});
