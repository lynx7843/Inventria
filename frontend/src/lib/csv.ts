/**
 * Rows to CSV text: every cell quoted with inner quotes doubled, and any cell a
 * spreadsheet would run as a formula (= + - @ tab CR) prefixed with ' so it opens as text.
 */
export function toCsv(rows: string[][]): string {
	return rows.map((row) => row.map(cell).join(',')).join('\r\n');
}

function cell(value: string): string {
	const safe = /^[=+\-@\t\r]/.test(value) && !/^-?\d+(\.\d+)?$/.test(value) ? `'${value}` : value;
	return `"${safe.replace(/"/g, '""')}"`;
}
