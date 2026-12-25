<script setup lang="ts">
import { ref } from 'vue'
import { useRouter } from 'vue-router'
import axios from 'axios'

defineProps<{ courseCount: number }>()

const router = useRouter()
const isOpen = ref(false)
const password = ref('')
const deleteCourses = ref(false)
const errorMessage = ref('')
const isDeleting = ref(false)

const toggleForm = () => {
  isOpen.value = !isOpen.value
  password.value = ''
  deleteCourses.value = false
  errorMessage.value = ''
}

const deleteAccount = async () => {
  errorMessage.value = ''
  isDeleting.value = true

  try {
    await axios.delete('/api/users/me', {
      headers: { Authorization: `Bearer ${localStorage.getItem('token')}` },
      data: { password: password.value, deleteCourses: deleteCourses.value }
    })

    localStorage.removeItem('token')
    localStorage.removeItem('role')
    await router.replace('/login')
  } catch (error) {
    errorMessage.value =
      axios.isAxiosError(error) && typeof error.response?.data === 'string' && error.response.data
        ? error.response.data
        : 'Nie udało się usunąć konta. Spróbuj ponownie.'
  } finally {
    isDeleting.value = false
  }
}
</script>

<template>
  <section class="mt-10 rounded-xl border border-red-200 bg-white p-6 shadow-sm">
    <div class="flex flex-wrap items-center justify-between gap-4">
      <div>
        <h2 class="text-lg font-bold text-charcoal-brown">Usuń konto</h2>
        <p class="mt-1 text-sm text-gray-600">Tej czynności nie można cofnąć.</p>
      </div>
      <button
        type="button"
        :aria-expanded="isOpen"
        class="rounded-lg border border-red-300 px-4 py-2 text-sm font-bold text-red-700 transition-colors hover:bg-red-600 hover:text-white"
        @click="toggleForm"
      >
        {{ isOpen ? 'Anuluj' : 'Usuń konto' }}
      </button>
    </div>

    <form v-if="isOpen" class="mt-5 space-y-4 border-t border-red-100 pt-5" @submit.prevent="deleteAccount">
      <label v-if="courseCount > 0" class="flex items-start gap-3 text-sm text-charcoal-brown">
        <input v-model="deleteCourses" type="checkbox" required class="mt-1 accent-red-600" />
        <span>
          Usuń też wszystkie moje kursy ({{ courseCount }}). Kursanci stracą do nich dostęp i swoje postępy.
        </span>
      </label>

      <label class="block text-sm font-semibold text-charcoal-brown">
        Potwierdź hasłem
        <input
          v-model="password"
          type="password"
          autocomplete="current-password"
          required
          class="mt-2 w-full rounded-lg border border-silver bg-floral-white px-4 py-3 font-normal outline-none focus:border-red-500 focus:ring-2 focus:ring-red-500/20"
        />
      </label>

      <p v-if="errorMessage" role="alert" class="rounded-lg bg-red-50 p-3 text-sm text-red-700">{{ errorMessage }}</p>

      <button
        type="submit"
        :disabled="isDeleting"
        class="rounded-lg bg-red-600 px-5 py-2.5 font-bold text-white transition-colors hover:bg-red-700 disabled:opacity-60"
      >
        {{ isDeleting ? 'Usuwanie...' : 'Usuń konto na stałe' }}
      </button>
    </form>
  </section>
</template>
