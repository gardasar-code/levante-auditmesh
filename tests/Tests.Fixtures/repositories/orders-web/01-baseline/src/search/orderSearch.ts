type Load = (text: string) => Promise<string[]>;

export class OrderSearch {
  results: string[] = [];
  private readonly load: Load;

  constructor(load: Load) {
    this.load = load;
  }

  async search(text: string): Promise<void> {
    this.results = await this.load(text);
  }
}
