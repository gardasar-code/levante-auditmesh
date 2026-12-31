type Load = (text: string) => Promise<string[]>;

export class CustomerSearch {
  results: string[] = [];
  private readonly load: Load;
  private latest = 0;

  constructor(load: Load) {
    this.load = load;
  }

  async search(text: string): Promise<void> {
    const current = ++this.latest;
    const found = await this.load(text);
    if (current === this.latest) {
      this.results = found;
    }
  }
}
