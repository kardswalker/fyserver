<script setup>
import { computed, onMounted, ref } from 'vue';

const Admin = window.Admin;
const hints = {
  Basic: '基础', Special: '特殊', OnlySpawnable: '仅能由效果生成', Candidate: '候选', Placeholder: '占位',
  Wildcards: '万能卡', Unknown: '编码表中有，但卡牌数据里查不到 cardset',
};
const sets = ref([]);
const saved = ref('');
const loading = ref(true);
const saving = ref(false);

const snapshot = () => JSON.stringify(sets.value.filter(s => !s.enabled).map(s => s.name));
const dirty = computed(() => !loading.value && snapshot() !== saved.value);
const total = computed(() => sets.value.reduce((sum, s) => sum + s.cards, 0));
const enabledCards = computed(() => sets.value.filter(s => s.enabled).reduce((sum, s) => sum + s.cards, 0));
const enabledSets = computed(() => sets.value.filter(s => s.enabled).length);
const disabledHeadquarters = computed(() => sets.value.filter(s => !s.enabled).reduce((sum, s) => sum + s.headquarters, 0));

function setAll(enabled) { sets.value.forEach(s => { s.enabled = enabled; }); }
async function load() {
  loading.value = true;
  try {
    const r = await Admin.api('/library/cardsets');
    if (!r?.cardSets) throw Error(r?.message || '读取卡牌库配置失败');
    sets.value = r.cardSets;
    saved.value = snapshot();
    loading.value = false;
  } catch (e) { Admin.banner(e.message, 'err'); }
}
async function save() {
  if (!enabledSets.value && !confirm('关闭全部 cardset 后，玩家的卡牌库会是空的。确定保存？')) return;
  saving.value = true;
  try {
    const disabled = sets.value.filter(s => !s.enabled).map(s => s.name);
    const r = await Admin.api('/library/cardsets', { method: 'PUT', body: { disabled } });
    Admin.banner(r?.message || '保存失败', r?.ok ? 'ok' : 'err');
    if (r?.ok) await load();
  } catch (e) { Admin.banner(e.message, 'err'); }
  finally { saving.value = false; }
}
onMounted(async () => { if (await Admin.ensureAuth()) await load(); });
</script>

<template>
  <main class="page"><div id="banner-host"></div><div class="page-head"><h1>卡牌库</h1><p>选择 <span class="mono">GET /players/{id}/library</span> 下发给玩家的卡牌包含哪些 cardset。</p></div>
    <section class="card">
      <div class="panel-head">
        <div><h2>启用的 cardset</h2><p class="muted">已启用 {{ enabledSets }} / {{ sets.length }} 个，共 {{ enabledCards }} / {{ total }} 张卡牌。保存后客户端重新登录生效。</p></div>
        <button class="btn btn--outline btn--small" type="button" @click="load">刷新</button>
      </div>
      <div class="btn-row">
        <button class="btn btn--outline btn--small" type="button" :disabled="loading" @click="setAll(true)">全部启用</button>
        <button class="btn btn--outline btn--small" type="button" :disabled="loading" @click="setAll(false)">全部关闭</button>
        <button class="btn btn--small" type="button" :disabled="!dirty || saving" @click="save">{{ saving ? '保存中…' : '保存' }}</button>
        <span v-if="dirty" class="muted">有未保存的修改</span>
      </div>
      <p v-if="disabledHeadquarters" class="muted">注意：关闭的 cardset 中包含 {{ disabledHeadquarters }} 张总部卡（card_location_*），可能影响组卡。</p>
      <div class="table-wrap">
        <div v-if="loading" class="empty">正在读取…</div>
        <table v-else class="md-table">
          <thead><tr><th>启用</th><th>cardset</th><th>卡牌数</th><th>其中总部卡</th><th>状态</th></tr></thead>
          <tbody>
            <tr v-for="s in sets" :key="s.name">
              <td><input :id="'set-' + s.name" v-model="s.enabled" type="checkbox" :aria-label="'启用 ' + s.name"></td>
              <td><label :for="'set-' + s.name"><b class="mono">{{ s.name }}</b> <span v-if="hints[s.name]" class="muted">{{ hints[s.name] }}</span></label></td>
              <td>{{ s.cards }}</td>
              <td>{{ s.headquarters || '—' }}</td>
              <td><span class="chip" :class="s.enabled ? 'chip--ok' : 'chip--off'">{{ s.enabled ? '启用' : '关闭' }}</span></td>
            </tr>
          </tbody>
        </table>
      </div>
    </section>
  </main>
</template>
