export default async function* report(events) {
  for await (const { type, data } of events) {
    if (type !== 'test:pass' && type !== 'test:fail') continue
    const { name, file, line, column, todo, skip, details } = data
    if (details.type === 'suite' && !details.error) continue
    const status = todo ? 'todo' : skip ? 'skipped' : type === 'test:pass' ? 'passed' : 'failed'
    yield JSON.stringify({ name, file, line, column, status, message: details.error?.message }) + '\n'
  }
}
