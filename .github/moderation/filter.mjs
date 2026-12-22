// Read only GitHub-rendered HTML. Never follow, resolve or print a comment URL.
// Ignore quoted reports, inline code and fenced/indented diagnostic output.
function prose(html) {
  const links = [];
  let text = '', depth = 0, anchor;
  for (const [part] of html.matchAll(/<[^>]*>|[^<]+/g)) {
    if (/^<(?:blockquote|pre|code|del)\b/i.test(part)) { depth++; continue; }
    if (/^<\/(?:blockquote|pre|code|del)>/i.test(part)) {
      depth = Math.max(0, depth - 1);
      // A redacted value after "password:" is still a value.
      text += part === '</code>' ? ' [code] ' : ' ';
      continue;
    }
    if (depth) continue;
    if (part[0] !== '<') { text += part; continue; }
    if (/^<\/?(?:p|br|li|div|h[1-6])\b/i.test(part)) text += ' ';
    if (part === '</a>' && anchor) {
      // A neighbouring diagnostics link must not exempt a second download.
      anchor.label = text.slice(anchor.offset).trim();
      text = text.slice(0, anchor.offset) + ' ';
      anchor = undefined;
    }
    if (!/^<a\s/i.test(part)) continue;
    const href = part.match(/\shref="([^"]+)"/i)?.[1];
    if (!href || !/^https?:\/\//i.test(href)) continue;
    anchor = { href: href.replaceAll('&amp;', '&'), offset: text.length };
    links.push(anchor);
  }
  return { text, links };
}

const download = /\b(?:download|install|extract|unzip|run|launch|execute|try (?:this|my)|grab (?:this|the))\b|скача(?:ть|й)|запусти|распакуй|установи/iu;
const securityOff = /\b(?:disable|turn off|deactivate|pause)\s+(?:your |the |windows |microsoft |real[- ]time ){0,3}(?:defender|antivirus|anti-virus|av|protection)\b|(?:отключи|выключи)\S*\s+(?:антивирус|защитник|defender)/iu;
const password = /(?:\b(?:password|passcode|pass|pwd)\b|пароль)\s*(?:[:=]|is\b)\s*\S|(?:password|пароль)\s+\d{3,}/iu;
const caution = /\b(?:malware|scam|spam|phishing|trojan|do not|don['’]t|never|avoid|unsafe|suspicious)\b|не скачива|не запуска|вредонос|мошенни|вирусы/iu;
const hosting = /(?:^|\.)(?:mediafire\.com|mega\.nz|gofile\.io|file\.io|drive\.google\.com|dropbox\.com|pixeldrain\.com|bit\.ly|tinyurl\.com|t\.me)$/i;
const lures = /\b(?:fix|patch|hotfix|solution|installer|setup|crack|unlock|update)\b|фикс|патч|решение/iu;

function assess({ href, offset, label = '' }, text) {
  let url;
  try { url = new URL(href); } catch { return 'allow'; }
  let path = url.pathname;
  try { path = decodeURIComponent(path); } catch { /* Keep malformed escapes literal. */ }
  const host = url.hostname.toLowerCase();
  if (host === 'github.com' && /^\/heyokay\/halobattery\/releases(?:\/|$)/i.test(url.pathname))
    return 'allow';
  // A displayed project URL must not silently point to a different host.
  const officialLabel = /^(?:https?:\/\/)?(?:github\.com\/heyokay\/halobattery|halobattery\.app)(?:[/?#]|$)/i;
  const disguised = officialLabel.test(label) && !officialLabel.test(url.origin + url.pathname);
  if (/\.(?:txt|log|json|jsonl|csv|pcap(?:ng)?|etl|dmp|png|jpe?g|gif|webp|mp4)$/i.test(path))
    return disguised ? 'review' : 'allow';

  // Keep the signals local to the link. A URL's own filename is not a call to action.
  const context = (text.slice(Math.max(0, offset - 280), offset) + ' ' + label + ' ' + text.slice(offset, offset + 320))
    .replace(/https?:\/\/\S+/gi, ' ').normalize('NFKC').replace(/[\u200b-\u200f\ufeff]/g, '')
    .replace(/\s+/g, ' ');
  const binary = /\.(?:exe|msi|scr|com|bat|cmd|ps1|vbs|js|lnk|jar|iso|dll)\/?$/i.test(path);
  const archive = /\.(?:zip|rar|7z|tgz|gz)\/?$/i.test(path);
  const hosted = hosting.test(host);
  const pitch = download.test(context);
  const bypass = securityOff.test(context);
  const locked = password.test(context);
  const bait = lures.test(context);
  const execute = /\b(?:run|execute|launch)\b|запусти/iu.test(context);
  const diagnostic = /(?:^|[/_. -])(?:logs?|diagnostics?|captures?|crashdump|traces?)(?:[/_. -]|$)/i.test(path)
    || /\b(?:logs?|diagnostics?|crash dump|pcap|traces?)\b|диагностик|логи/iu.test(context);
  if (diagnostic && !binary && !bypass && !(execute && bait)) return disguised ? 'review' : 'allow';

  // Require independent evidence. Reports warning others are never auto-hidden.
  if (!diagnostic && !caution.test(context) && pitch &&
      ((bypass && (binary || archive || hosted)) || (locked && (bait || execute) && (archive || hosted))))
    return 'hide';
  if (disguised || bypass || (hosted && bait) || (locked && (binary || archive || hosted || pitch)) ||
      (binary && (execute || (pitch && (hosted || bait)))) ||
      ((archive || hosted) && pitch && (bait || execute)))
    return 'review';
  return 'allow';
}

export function classify(html) {
  const { text, links } = prose(html);
  let result = 'allow';
  for (const link of links) {
    const verdict = assess(link, text);
    if (verdict === 'hide') return verdict;
    if (verdict === 'review') result = verdict;
  }
  return result;
}
