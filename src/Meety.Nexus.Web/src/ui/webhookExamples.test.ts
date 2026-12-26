import { expect, test } from 'vitest';
import { webhookExamples } from './webhookExamples';

test('the examples post to the webhook with its token, in a header or in the address', () => {
  const [header, address, script] = webhookExamples('https://nexus.example/hooks/abc', 'abc');
  expect(header?.code).toContain("curl -X POST 'https://nexus.example/hooks' \\");
  expect(header?.code).toContain("-H 'Authorization: Bearer abc'");
  expect(address?.code).toContain("curl -X POST 'https://nexus.example/hooks/abc' \\");
  expect(address?.code).not.toContain('Authorization');
  expect(script?.code).toContain("await fetch('https://nexus.example/hooks', {");
  expect(script?.code).toContain("Authorization: 'Bearer abc'");
});
