export interface Line {
  price: number;
  quantity?: number;
}

export function lineTotal(line: Line): number {
  return line.price * (line.quantity || 1);
}

export function linePieces(line: Line): number {
  return line.quantity ?? 1;
}
