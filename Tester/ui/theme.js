try {
  document.documentElement.classList.toggle('dark',localStorage.getItem('bb.tester.theme')!=='light')
} catch {}
