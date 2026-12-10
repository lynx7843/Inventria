import { describe, expect, it } from 'vitest';
import { toCsv } from './csv';

describe('toCsv', () => {
	it('quotes cells and doubles inner quotes', () => {
		expect(
			toCsv([
				['a', 'say "hi"'],
				['1', 'x,y']
			])
		).toBe('"a","say ""hi"""\r\n"1","x,y"');
	});

	it('defuses spreadsheet formulas but keeps negative numbers', () => {
		expect(toCsv([['=HYPERLINK("http://evil.example","x")', '+1', '@SUM(A1)', '-5', '-2.5']])).toBe(
			'"\'=HYPERLINK(""http://evil.example"",""x"")","\'+1","\'@SUM(A1)","-5","-2.5"'
		);
	});
});
