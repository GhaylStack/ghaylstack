// Historical data remains separately licensed and unreachable by the product language selector.
const resources = import.meta.glob<Record<string,string>>("./pt-BR/*.json", { import: "default", eager: true });
export default Object.fromEntries(Object.entries(resources).map(([path, labels]) => [path.slice(8,-5), labels]));
