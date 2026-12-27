import { test as base, expect } from '@playwright/test';
import fs from 'node:fs';
import { committedFixture, dataRoot } from './global-setup';

base('nothing writes into the committed fixture', () => {
  const stories = `${committedFixture}/stories`;
  expect(fs.globSync('**/*.edit-*.json', { cwd: stories })).toEqual([]);
  expect(fs.existsSync(`${committedFixture}/reviews`)).toBe(false);
  expect(dataRoot()).not.toBe(committedFixture);
  expect(dataRoot().startsWith(fs.realpathSync(process.env['TMPDIR'] ?? '/tmp'))).toBe(true);
});
