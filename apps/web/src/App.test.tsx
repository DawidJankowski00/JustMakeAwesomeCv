import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import i18n from './i18n';
import { App } from './App';

describe('App', () => {
  beforeEach(async () => {
    await i18n.changeLanguage('en');
  });

  it('renders the product name and the development status', () => {
    render(<App />);

    expect(screen.getByRole('heading', { level: 1, name: 'JustMakeAwsomeCv' })).toBeInTheDocument();
    expect(screen.getByRole('status')).toHaveTextContent('Early development');
  });

  it('switches the interface to Polish', async () => {
    render(<App />);

    await userEvent.selectOptions(screen.getByRole('combobox', { name: 'Language' }), 'pl');

    expect(await screen.findByRole('status')).toHaveTextContent('Wczesna faza rozwoju');
  });
});
