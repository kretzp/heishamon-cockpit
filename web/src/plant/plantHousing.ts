/* Exact known-model lookup. Unrecognized identifiers never imply a device shape. */
import { aquareaModels, type AquareaProfile } from './aquareaProfiles.ts';
export type ResolvedProfile = AquareaProfile & { known: boolean };
type Family = { label: string; width: number; height: number; fans: number; dark?: boolean; grille?: boolean };
export const housingProfilesSource = 'Cockpit.Domain/HeatPumpModels.cs';
  export const families: Readonly<Record<string, Family>> = Object.freeze({
    'mono-low': { label: 'H / J · Monoblock', width: 1283, height: 865, fans: 1 },
    'mono-tall': { label: 'H / J · T-CAP Monoblock', width: 1283, height: 1410, fans: 2 },
    'split-small': { label: 'H / J · Split kompakt', width: 824, height: 622, fans: 1 },
    'split-medium': { label: 'H / J · Split Standard', width: 900, height: 795, fans: 1 },
    'split-tall': { label: 'H · Split / T-CAP', width: 900, height: 1340, fans: 2 },
    'quiet-wide': { label: 'H · Super Quiet', width: 1283, height: 1410, fans: 2 },
    'k-medium': { label: 'K · High Performance', width: 875, height: 795, fans: 1, dark: true, grille: true },
    'k-tall': { label: 'K · HP groß / T-CAP', width: 900, height: 1340, fans: 2, dark: true, grille: true },
    l: { label: 'L · Hydraulik-Split', width: 980, height: 996, fans: 1, dark: true, grille: true },
    m: { label: 'M · T-CAP', width: 1200, height: 1520, fans: 2, dark: true },
    generic: { label: 'Neutrales Ersatzbild · Modell unbekannt', width: 1000, height: 1000, fans: 1 }
  });
  export const models = aquareaModels;
  const normalize = (value: string) => value.trim().replace(/\s+/g, ' ').toUpperCase();

  export function resolve(value: unknown): ResolvedProfile {
    const raw = typeof value === 'string' ? value.trim() : typeof value === 'number' && Number.isInteger(value) ? String(value) : '';
    const identifier = normalize(raw);
    const model = models.find(m => m.signature === identifier || (m.id !== null && String(m.id) === raw));
    // Exact display names are also useful when a snapshot adapter has resolved the signature already.
    const named = model || models.find(m => normalize(m.name) === identifier);
    return named ? { ...named, known: true } : { known: false, name: 'Aquarea · Modell unbekannt', family: 'generic', type: 'none', generation: '', signature: raw, id: null };
  }

  export function layout(profile: AquareaProfile) {
    const f = families[profile.family] || families.generic;
    const hasIndoor = profile.type === 'aio' || profile.type === 'wall';
    const modern = ['K', 'L', 'M'].includes(profile.generation);
    const outdoorWidth = profile.family === 'split-medium' && profile.generation === 'J' ? 875 : f.width;
    // Panasonic front dimensions: wall modules 500 x 892; H/J towers 598 x 1800;
    // K/L/M 185 L towers 599 x 1642; M ...E83 is the 260 L / 2036 mm tower.
    const indoorWidth = hasIndoor ? (profile.type === 'wall' ? 500 : modern ? 599 : 598) : 0;
    const indoorHeight = hasIndoor ? (profile.type === 'wall' ? 892 : !modern ? 1800 : /M9E83$/.test((profile.name || '').split(' / ')[0]) ? 2036 : 1642) : 0;
    const gap = hasIndoor ? 28 : 0;
    const scale = Math.min((237 - gap) / (outdoorWidth + indoorWidth), 214 / Math.max(f.height, indoorHeight));
    const totalWidth = (outdoorWidth + indoorWidth) * scale + gap;
    const left = 42 + (237 - totalWidth) / 2;
    const outdoor = { x: left, y: 350 - f.height * scale, width: outdoorWidth * scale, height: f.height * scale, mmWidth: outdoorWidth, mmHeight: f.height };
    const indoor = hasIndoor ? { x: left + outdoor.width + gap, y: 350 - indoorHeight * scale, width: indoorWidth * scale, height: indoorHeight * scale, mmWidth: indoorWidth, mmHeight: indoorHeight } : null;
    const owner = indoor || outdoor;
    const pump = { x: owner.x + owner.width * .65, y: owner.y + owner.height * .67, radius: Math.min(9, owner.width * .16) };
    return { outdoor, indoor, scale, pump };
  }
