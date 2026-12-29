export function strength(password:string) {
  if (password.length < 8) return "weak";
  const score = [/[a-z]/,/[A-Z]/,/\d/,/[^a-zA-Z0-9]/,/.{12}/].filter(pattern=>pattern.test(password)).length;
  return score >= 4 ? "strong" : score===3 ? "fair" : "weak";
}
