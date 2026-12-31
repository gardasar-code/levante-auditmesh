#!/usr/bin/env node
// Facts about TypeScript and JavaScript for AuditMesh. It reads files and runs none of them.
// /input/request.json: {"files": ["src/a.ts"], "others": ["tsconfig.json"]}; they are in /input/repository. Every line of the output
// is the JSON of one of the files, in the form of FileFacts of AuditMesh.Application.
import fs from 'node:fs';
import path from 'node:path';
import ts from 'typescript';

const input = process.argv[2] ?? '/input';
const root = '/repository';
const { files, others = [] } = JSON.parse(fs.readFileSync(path.join(input, 'request.json'), 'utf8'));
const texts = new Map([...files, ...others].map((file) => [`${root}/${file}`, fs.readFileSync(path.join(input, 'repository', file), 'utf8').replace(/^\uFEFF/, '')]));
const libraries = path.dirname(ts.getDefaultLibFilePath({}));

// Conditions a reader can check in the text. Errors about types are left out: packages are not installed, so most of them would be wrong.
const known = new Set([2367, 2454, 2531, 2532, 2533, 2722, 2774, 2801, 2872, 2873, 7027, 7029, 18047, 18048, 18049]);
const maxNotices = 50;

/** Only values are taken from a project file. Nothing it names is loaded. */
function readProject() {
  const settings = [...texts.keys()].filter((file) => /\/tsconfig\.json$/.test(file)).sort((a, b) => a.length - b.length)[0];
  const { config } = settings ? ts.parseConfigFileTextToJson(settings, texts.get(settings)) : { config: {} };
  const given = config?.compilerOptions ?? {};
  const strict = given.strict === true;
  const paths = given.paths && typeof given.paths === 'object' && Object.values(given.paths).every((item) => Array.isArray(item) && item.every((one) => typeof one === 'string')) ? given.paths : undefined;
  return {
    strict, strictNullChecks: strict || given.strictNullChecks === true, allowUnreachableCode: false, allowJs: true, checkJs: false, noEmit: true, skipLibCheck: true, types: [],
    jsx: ts.JsxEmit.Preserve, target: ts.ScriptTarget.ESNext, module: ts.ModuleKind.ESNext, moduleResolution: ts.ModuleResolutionKind.Bundler, allowImportingTsExtensions: true,
    ...(paths ? { paths, pathsBasePath: path.posix.join(path.posix.dirname(settings), typeof given.baseUrl === 'string' ? given.baseUrl : '.') } : {}),
  };
}

const readText = (file) => texts.get(file) ?? (path.dirname(file) === libraries && fs.existsSync(file) ? fs.readFileSync(file, 'utf8') : undefined);
const options = readProject();
const folders = new Set([...texts.keys()].flatMap((file) => file.split('/').map((_, index, parts) => parts.slice(0, index).join('/'))));
const program = ts.createProgram([...texts.keys()].filter((file) => /\.[cm]?[jt]sx?$/.test(file)), options, {
  fileExists: (file) => readText(file) !== undefined,
  readFile: readText,
  directoryExists: (folder) => folders.has(folder),
  getDirectories: () => [],
  realpath: (file) => file,
  getSourceFile: (file, target) => {
    const text = readText(file);
    return text === undefined ? undefined : ts.createSourceFile(file, text, target, true);
  },
  getDefaultLibFileName: (given) => path.join(libraries, ts.getDefaultLibFileName(given)),
  getDefaultLibLocation: () => libraries,
  getCurrentDirectory: () => root,
  getCanonicalFileName: (file) => file,
  useCaseSensitiveFileNames: () => true,
  getNewLine: () => '\n',
  writeFile: () => {},
});
const checker = program.getTypeChecker();
const line = (node) => node.getSourceFile().getLineAndCharacterOfPosition(node.getStart()).line + 1;
const lastLine = (node) => node.getSourceFile().getLineAndCharacterOfPosition(node.getEnd()).line + 1;
const relative = (node) => node.getSourceFile().fileName.slice(root.length + 1);

const isFunction = (node) => ts.isFunctionLike(node) && !!node.body;

/** The declaration that gives a function its name: itself, a variable, a property. */
function named(node) {
  if (node.name && (ts.isIdentifier(node.name) || ts.isStringLiteral(node.name) || ts.isPrivateIdentifier(node.name))) {
    return node.name.text;
  }

  if (ts.isConstructorDeclaration(node)) {
    return 'constructor';
  }

  let parent = node.parent;
  while (parent && (ts.isCallExpression(parent) || ts.isParenthesizedExpression(parent) || ts.isAsExpression(parent))) {
    // const Screen = memo(() => ...)
    parent = parent.parent;
  }

  return parent && (ts.isVariableDeclaration(parent) || ts.isPropertyAssignment(parent) || ts.isPropertyDeclaration(parent)) && ts.isIdentifier(parent.name) ? parent.name.text
    : ts.isExportAssignment(node.parent) || node.modifiers?.some((item) => item.kind === ts.SyntaxKind.DefaultKeyword) ? 'default' : null;
}

function fullName(node) {
  const names = [];
  for (let current = node; current; current = current.parent) {
    const name = isFunction(current) ? named(current) : ts.isClassLike(current) || ts.isModuleDeclaration(current) ? current.name?.text : null;
    if (name) {
      names.unshift(name);
    }
  }

  return names.join('.');
}

/** The function of this repository that a call leads to. */
function target(expression) {
  let symbol = checker.getSymbolAtLocation(expression);
  if (symbol && symbol.flags & ts.SymbolFlags.Alias) {
    symbol = checker.getAliasedSymbol(symbol);
  }

  let declaration = symbol?.valueDeclaration ?? symbol?.declarations?.[0];
  if (!declaration || !texts.has(declaration.getSourceFile().fileName)) {
    return null;
  }

  if (ts.isClassLike(declaration)) {
    return { path: relative(declaration), member: declaration.name?.text ?? 'default' };
  }

  if (!isFunction(declaration)) {
    let found = null;
    const visit = (node) => {
      found ??= isFunction(node) ? node : null;
      return found ? undefined : ts.forEachChild(node, visit);
    };
    visit(declaration);
    declaration = found && named(found) === symbol.name ? found : null;
  }

  const member = declaration ? fullName(declaration) : '';
  return member ? { path: relative(declaration), member } : null;
}

function describe(node) {
  const flow = { branches: 0, loops: 0, exits: 0, awaits: 0, catches: 0 };
  const calls = [];
  const visit = (current) => {
    if (isFunction(current) && named(current) && current !== node) {
      return; // It is described on its own.
    }

    switch (current.kind) {
      case ts.SyntaxKind.IfStatement: case ts.SyntaxKind.ConditionalExpression: case ts.SyntaxKind.CaseClause: flow.branches++; break;
      case ts.SyntaxKind.ForStatement: case ts.SyntaxKind.ForInStatement: case ts.SyntaxKind.ForOfStatement: case ts.SyntaxKind.WhileStatement: case ts.SyntaxKind.DoStatement: flow.loops++; break;
      case ts.SyntaxKind.ReturnStatement: case ts.SyntaxKind.ThrowStatement: flow.exits++; break;
      case ts.SyntaxKind.AwaitExpression: flow.awaits++; break;
      case ts.SyntaxKind.CatchClause: flow.catches++; break;
      case ts.SyntaxKind.BinaryExpression:
        flow.branches += [ts.SyntaxKind.AmpersandAmpersandToken, ts.SyntaxKind.BarBarToken, ts.SyntaxKind.QuestionQuestionToken].includes(current.operatorToken.kind) ? 1 : 0;
        break;
      default:
    }

    const called = ts.isCallExpression(current) || ts.isNewExpression(current) ? current.expression : ts.isJsxOpeningLikeElement(current) ? current.tagName : null;
    const found = called ? target(ts.isPropertyAccessExpression(called) ? called.name : called) : null;
    if (found) {
      calls.push({ line: line(current), ...found });
    }

    ts.forEachChild(current, visit);
  };
  visit(node);
  return { name: fullName(node), startLine: line(node), endLine: lastLine(node), flow, calls };
}

for (const file of files.filter((item) => /\.[cm]?[jt]sx?$/.test(item))) {
  const source = program.getSourceFile(`${root}/${file}`);
  const broken = program.getSyntacticDiagnostics(source)[0];
  if (broken) {
    console.log(JSON.stringify({ path: file, brokenLine: source.getLineAndCharacterOfPosition(broken.start ?? 0).line + 1 }));
    continue;
  }

  const members = [];
  const visit = (node) => {
    if (isFunction(node) && named(node)) {
      members.push(describe(node));
    }

    ts.forEachChild(node, visit);
  };
  visit(source);
  // JavaScript is not checked by the compiler, so it has no notices.
  const notices = [...program.getSemanticDiagnostics(source), ...program.getSuggestionDiagnostics?.(source) ?? []]
    .filter((item) => known.has(item.code)).slice(0, maxNotices)
    .map((item) => ({ line: source.getLineAndCharacterOfPosition(item.start ?? 0).line + 1, code: `TS${item.code}`, text: ts.flattenDiagnosticMessageText(item.messageText, ' ').slice(0, 300) }));
  console.log(JSON.stringify({ path: file, members, notices }));
}
