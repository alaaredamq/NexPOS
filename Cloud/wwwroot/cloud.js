// Coduo Cloud's server pages (the shop's connect page): copy buttons. The provider console is a separate app (/console). No dependencies.

// ---- copy: <button data-copy="#selector"> copies that element's text ----
document.addEventListener('click', async (event) => {
  const button = event.target.closest('[data-copy]')
  if (!button) return
  const source = document.querySelector(button.dataset.copy)
  if (!source) return
  const text = source.textContent.trim()
  try {
    await navigator.clipboard.writeText(text)
  } catch {
    const range = document.createRange()
    range.selectNodeContents(source)
    const selection = window.getSelection()
    selection.removeAllRanges()
    selection.addRange(range)
    document.execCommand('copy')
  }
  const label = button.querySelector('.label') ?? button
  const original = label.textContent
  label.textContent = 'Copied'
  setTimeout(() => { label.textContent = original }, 1600)
})
