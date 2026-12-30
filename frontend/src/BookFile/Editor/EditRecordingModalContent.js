import PropTypes from 'prop-types';
import React, { Component } from 'react';
import Alert from 'Components/Alert';
import Form from 'Components/Form/Form';
import FormGroup from 'Components/Form/FormGroup';
import FormInputGroup from 'Components/Form/FormInputGroup';
import FormLabel from 'Components/Form/FormLabel';
import Button from 'Components/Link/Button';
import SpinnerButton from 'Components/Link/SpinnerButton';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { inputTypes, kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';

class EditRecordingModalContent extends Component {

  //
  // Lifecycle

  constructor(props, context) {
    super(props, context);

    this.state = {
      narrator: props.narrator ?? '',
      recording: props.recording ?? ''
    };
  }

  //
  // Listeners

  onInputChange = ({ name, value }) => {
    this.setState({ [name]: value });
  };

  onSavePress = () => {
    this.props.onSavePress(this.state);
  };

  //
  // Render

  render() {
    const {
      otherNames,
      isSaving,
      hasSaveError,
      onModalClose
    } = this.props;

    const {
      narrator,
      recording
    } = this.state;

    const isUnchanged = recording.trim() === (this.props.recording ?? '');
    const isTaken = !isUnchanged && otherNames.some((x) => x.trim().toLowerCase() === recording.trim().toLowerCase());

    return (
      <ModalContent onModalClose={onModalClose}>
        <ModalHeader>
          {translate('EditRecording')}
        </ModalHeader>

        <ModalBody>
          {
            hasSaveError ?
              <Alert kind={kinds.DANGER}>
                {translate('EditRecordingSaveError')}
              </Alert> :
              null
          }

          <Form>
            <FormGroup>
              <FormLabel>
                {translate('Narrator')}
              </FormLabel>

              <FormInputGroup
                type={inputTypes.TEXT}
                name="narrator"
                value={narrator}
                onChange={this.onInputChange}
              />
            </FormGroup>

            <FormGroup>
              <FormLabel>
                {translate('RecordingName')}
              </FormLabel>

              <FormInputGroup
                type={inputTypes.TEXT}
                name="recording"
                value={recording}
                placeholder={translate('MainRecording')}
                helpText={translate('RecordingNameHelpText')}
                errors={isTaken ? [{ message: translate('RecordingNameTaken') }] : []}
                onChange={this.onInputChange}
              />
            </FormGroup>
          </Form>
        </ModalBody>

        <ModalFooter>
          <Button onPress={onModalClose}>
            {translate('Cancel')}
          </Button>

          <SpinnerButton
            kind={kinds.SUCCESS}
            isSpinning={isSaving}
            isDisabled={isTaken}
            onPress={this.onSavePress}
          >
            {translate('Save')}
          </SpinnerButton>
        </ModalFooter>
      </ModalContent>
    );
  }
}

EditRecordingModalContent.propTypes = {
  narrator: PropTypes.string,
  recording: PropTypes.string,
  otherNames: PropTypes.arrayOf(PropTypes.string).isRequired,
  isSaving: PropTypes.bool.isRequired,
  hasSaveError: PropTypes.bool.isRequired,
  onSavePress: PropTypes.func.isRequired,
  onModalClose: PropTypes.func.isRequired
};

export default EditRecordingModalContent;
