<script setup lang="ts">
defineProps<{ title: string }>()
</script>

<template>
  <article
    class="mx-auto my-8 w-full max-w-3xl rounded-2xl border border-silver/70 bg-white p-6 leading-relaxed text-charcoal-brown shadow-sm md:p-10
      [&_a]:font-semibold [&_a]:text-spicy-paprika [&_a:hover]:underline
      [&_h2]:mt-8 [&_h2]:mb-3 [&_h2]:text-xl [&_h2]:font-bold
      [&_p]:mb-3
      [&_ol]:list-decimal [&_ol]:space-y-2 [&_ol]:pl-6
      [&_ul]:my-2 [&_ul]:list-[lower-alpha] [&_ul]:space-y-1 [&_ul]:pl-6"
  >
    <h1 class="mb-6 text-3xl font-extrabold md:text-4xl">{{ title }}</h1>
    <slot />
  </article>
</template>
