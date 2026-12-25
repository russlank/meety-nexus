import { plainMessage } from '@meety-labs/ui';
import { expect, test } from 'vitest';
import examples from '../../../../doc/api/message-format-examples.json?raw';

/** The published examples of the message format, which other clients check themselves against. */
const published = JSON.parse(examples) as {
  format: string;
  examples: { text: string; plain: string }[];
};

test.each(published.examples)('the plain form of $text is as published', ({ text, plain }) => {
  expect(plainMessage(text)).toBe(plain);
});
