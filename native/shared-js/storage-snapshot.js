
JSON.stringify({
  local: Object.entries(localStorage || {}),
  session: Object.entries(sessionStorage || {}),
  cookies: document.cookie || ''
})
