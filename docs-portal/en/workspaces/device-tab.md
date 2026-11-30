---
layout: doc
---

# Redirecting to System Workspace...

The documentation for Workspace Tab 1 (`Ctrl+1`) has been standardized and relocated to:

👉 **[1. System Workspace (`Ctrl+1`)](/workspaces/system-tab)**

<script setup>
import { onMounted } from 'vue'
onMounted(() => {
  if (typeof window !== 'undefined') {
    window.location.replace('/workspaces/system-tab')
  }
})
</script>
