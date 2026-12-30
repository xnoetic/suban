// 图示按钮：看到的是图，名字放在提示和读屏里。图示都画在 _Icons.cshtml。
const NS = 'http://www.w3.org/2000/svg';

export function icon(name) {
  const svg = document.createElementNS(NS, 'svg');
  svg.setAttribute('class', 'icon');
  svg.setAttribute('aria-hidden', 'true');
  svg.append(document.createElementNS(NS, 'use'));
  svg.firstChild.setAttribute('href', `#i-${name}`);
  return svg;
}

/** 换图示和名字；同一个就不动，免得读屏重念。 */
export function draw(button, name, label) {
  if (button.dataset.icon === name && button.title === label) return button;
  button.dataset.icon = name;
  button.replaceChildren(icon(name));
  button.title = label;
  button.setAttribute('aria-label', label);
  return button;
}

export function sign(name, label, run, className = 'plain sign') {
  const b = Object.assign(document.createElement('button'), { type: 'button', className });
  b.addEventListener('click', () => run(b));
  return draw(b, name, label);
}
