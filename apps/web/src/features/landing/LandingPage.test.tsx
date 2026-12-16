import { screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from '../../i18n';
import { renderApp } from '../../test-utils';

describe('LandingPage', () => {
  beforeEach(async () => {
    await i18n.changeLanguage('en');
  });

  it('renders the product name, the editor link and the development status', async () => {
    await renderApp('/');

    expect(
      screen.getByRole('heading', { level: 1, name: 'JustMakeAwesomeCv' }),
    ).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Create your CV' })).toHaveAttribute('href', '/editor');
    expect(screen.getByRole('status')).toHaveTextContent('Early development');
  });

  it('switches the interface to Polish', async () => {
    await renderApp('/');

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Language' }), 'pl');

    expect(await screen.findByRole('link', { name: 'Utwórz CV' })).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('Wczesna faza rozwoju');
  });
});
