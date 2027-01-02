import { useTranslation } from 'react-i18next';

const known = ['correctness', 'reliability', 'contracts', 'security'] as const;

/** The name of a point of view. One that this portal does not know keeps its id. */
export function useProfileName(): (id: string) => string {
  const { t } = useTranslation();
  return (id) => {
    const name = known.find((item) => item === id);
    return name ? t(`profile.${name}`) : id;
  };
}
